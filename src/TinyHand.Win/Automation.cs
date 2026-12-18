using System.IO.Pipes;
using System.Text;

namespace TinyHand;

internal readonly record struct Command(string Action, string? Argument = null)
{
    internal static bool TryParse(string text, out Command command)
    {
        command = default;
        if (text is "open" or "settings")
        {
            command = new(text);
            return true;
        }
        if (text.Length > 128 || !text.StartsWith("tinyhand://", StringComparison.OrdinalIgnoreCase))
            return false;
        string[] fields = text["tinyhand://".Length..].TrimEnd('/').ToLowerInvariant().Split('/');
        if (fields.Length == 1 && fields[0] is "on" or "off" or "toggle" or "clear" or "sound")
        {
            command = new(fields[0]);
            return true;
        }
        if (fields.Length != 2)
            return false;
        string argument = fields[1];
        if (fields[0] == "style" && argument.Length is > 0 and <= 32
            && argument.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            || fields[0] == "sound" && argument is "on" or "off" or "toggle")
        {
            command = new(fields[0], argument);
            return true;
        }
        return false;
    }
}

internal sealed class CommandPipe : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly Task listener;

    internal CommandPipe(string name, Action<Command> received, Action<string> error) =>
        listener = Listen(name, received, error, stop.Token);

    internal static void Send(string name, string command)
    {
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
        pipe.Connect(2000);
        pipe.Write(Encoding.ASCII.GetBytes(command));
    }

    private static async Task Listen(string name, Action<Command> received, Action<string> error, CancellationToken stop)
    {
        var buffer = new byte[129];
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var read = CancellationTokenSource.CreateLinkedTokenSource(stop);
                read.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    int count = await pipe.ReadAtLeastAsync(buffer, buffer.Length, false, read.Token).ConfigureAwait(false);
                    if (count < buffer.Length && Command.TryParse(Encoding.ASCII.GetString(buffer, 0, count), out var command))
                        received(command);
                    else
                        error(UiText.Get("Ignored an invalid TinyHand command."));
                }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                {
                    error(UiText.Get("Timed out reading a TinyHand command."));
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (IOException ex)
            {
                error(UiText.Format("TinyHand automation: {0}", ex.Message));
                try { await Task.Delay(500, stop).ConfigureAwait(false); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        listener.GetAwaiter().GetResult();
        stop.Dispose();
    }
}
