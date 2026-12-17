using System.Globalization;

namespace TinyHand;

internal static class UiText
{
    private static volatile bool chinese = UsesChinese("system", CultureInfo.CurrentUICulture);
    internal static IReadOnlyList<(string Id, string Label)> Languages { get; } =
        [("system", "System default"), ("en", "English"), ("zh-CN", "简体中文")];

    internal static bool Supports(string? preference) => Languages.Any(item => item.Id == preference);

    internal static bool UsesChinese(string preference, CultureInfo culture) =>
        preference == "zh-CN" || preference == "system" && culture.TwoLetterISOLanguageName == "zh";

    internal static void SetLanguage(string preference) => chinese = UsesChinese(preference, CultureInfo.CurrentUICulture);
    internal static string Get(string text) => chinese && Zh.TryGetValue(text, out string? translation) ? translation : text;
    internal static string Format(string text, params object?[] values) => string.Format(Get(text), values);

    private static readonly Dictionary<string, string> Zh = new()
    {
        ["TinyHand Settings"] = "TinyHand 设置",
        ["TinyHand (on)"] = "TinyHand（已开启）",
        ["TinyHand (off)"] = "TinyHand（已关闭）",
        ["Turn on"] = "开启指针",
        ["Turn off"] = "关闭指针",
        ["Tap sound"] = "点击音效",
        ["Pointer"] = "指针",
        ["Clear drawing"] = "清除批注",
        ["Settings..."] = "设置…",
        ["Quit TinyHand"] = "退出 TinyHand",
        ["Click-through"] = "点击穿透",
        ["Mute"] = "静音",
        ["Unmute"] = "取消静音",
        ["Clear"] = "清除",
        ["Exit"] = "退出",
        ["Language"] = "语言",
        ["System default"] = "跟随系统",
        ["Custom hands"] = "自定义手型",
        ["Remove custom hand"] = "删除自定义手型",
        ["Remove {0} from TinyHand?"] = "从 TinyHand 删除「{0}」？",
        ["Import transparent PNG..."] = "导入透明 PNG…",
        ["PNG images (*.png)"] = "PNG 图像 (*.png)",
        ["Toolbar pins (up to 8)"] = "工具栏固定项（最多 8 个）",
        ["Pointer size (% of screen)"] = "指针大小（屏幕百分比）",
        ["Stick shadow"] = "指针杆阴影",
        ["Appearance"] = "外观",
        ["Show toolbar"] = "显示工具栏",
        ["Ink color"] = "画笔颜色",
        ["Fade seconds (0 = keep)"] = "淡出秒数（0 表示保留）",
        ["Preview"] = "试听",
        ["Play tap sound for"] = "为以下指针播放音效",
        ["Hands"] = "手型",
        ["Laser"] = "激光点",
        ["Hold to click through"] = "按住以穿透点击",
        ["Keep pointer visible"] = "保留指针显示",
        ["Click-through gesture"] = "穿透点击手势",
        ["Double Shift toggles click-through"] = "连按两次 Shift 切换点击穿透",
        ["Toggle shortcut"] = "开关快捷键",
        ["Clear shortcut"] = "清除批注快捷键",
        ["Windows integration"] = "Windows 集成",
        ["Start at sign-in"] = "登录时启动",
        ["Register tinyhand:// links"] = "注册 tinyhand:// 链接",
        ["Save"] = "保存",
        ["Cancel"] = "取消",
        ["Off"] = "关闭",
        ["Match pointer"] = "匹配指针",
        ["Red"] = "红色", ["Orange"] = "橙色", ["Yellow"] = "黄色", ["Green"] = "绿色",
        ["Blue"] = "蓝色", ["Purple"] = "紫色", ["White"] = "白色", ["Black"] = "黑色",
        ["Lavender toy"] = "薰衣草玩具", ["Cursor glove"] = "指针手套", ["Coral vinyl"] = "珊瑚色橡胶",
        ["Plush"] = "毛绒", ["Robot"] = "机器人", ["Bubblegum"] = "泡泡糖", ["Sky"] = "天空",
        ["Mint"] = "薄荷", ["Lemon"] = "柠檬", ["Midnight"] = "午夜", ["Chrome"] = "镀铬",
        ["Holo"] = "全息", ["Fuzzy"] = "绒毛", ["Wood"] = "木头", ["Marble"] = "大理石",
        ["Terrazzo"] = "水磨石", ["Glass"] = "玻璃", ["Jelly"] = "果冻", ["Pastel"] = "粉彩",
        ["Pixel"] = "像素", ["Low poly"] = "低多边形", ["Knit"] = "针织", ["Skeleton"] = "骷髅",
        ["Astronaut"] = "宇航员", ["Space"] = "太空", ["Monster"] = "怪兽", ["Water"] = "水滴",
        ["Lava"] = "熔岩", ["Grass"] = "草地", ["Cactus"] = "仙人掌", ["Chocolate"] = "巧克力",
        ["Cloud"] = "云朵", ["Mech"] = "机甲", ["Neon"] = "霓虹", ["Leaf"] = "树叶",
        ["Gingerbread"] = "姜饼", ["Laser dot"] = "激光点",
        ["Give the PNG a name before importing it."] = "请先为 PNG 文件命名，再导入。",
        ["Pin at most eight styles in the toolbar."] = "工具栏最多可固定八个样式。",
        ["Choose a pointer, ink, sound and interaction key."] = "请选择指针、画笔颜色、音效和交互键。",
        ["The PNG must be smaller than 30 MB."] = "PNG 文件必须小于 30 MB。",
        ["The PNG must be between 32 and 4096 pixels on both sides."] = "PNG 的每条边必须在 32 到 4096 像素之间。",
        ["The PNG has no usable hand silhouette."] = "该 PNG 没有可用的手型轮廓。",
        ["Leave transparent padding around the hand."] = "请在手型周围保留透明边距。",
        ["Use one upright hand with a raised finger and no stick."] = "请使用一只竖直、手指向上且不带杆的手型。",
        ["Use an image with a flat wrist or cuff."] = "请使用手腕或袖口底部平齐的图像。",
        ["The built-in hand is missing its wrist."] = "内置手型缺少手腕。",
        ["The built-in hand is missing its rod."] = "内置手型缺少指针杆。",
        ["Preferences contain an invalid setting."] = "设置中包含无效值。",
        ["Preferences are empty."] = "设置文件为空。",
        ["Another application already owns tinyhand://."] = "tinyhand:// 已由其他应用注册。",
        ["Use two different shortcuts with Ctrl or Alt and a letter, digit, or function key."] =
            "请设置两个不同的快捷键，用 Ctrl 或 Alt 搭配字母、数字或功能键。",
        ["Toggle shortcut could not be registered (Windows error {0})."] = "无法注册开关快捷键（Windows 错误 {0}）。",
        ["Clear shortcut could not be registered (Windows error {0})."] = "无法注册清除批注快捷键（Windows 错误 {0}）。",
        ["One or more previous shortcuts could not be restored."] = "无法恢复一个或多个原有快捷键。",
        ["Use the tray or change the shortcuts in Settings."] = "请使用系统托盘，或在设置中更改快捷键。",
        ["Could not read preferences; using defaults. {0}"] = "无法读取设置，已使用默认值。{0}",
        ["Could not turn on the pointer: {0}"] = "无法开启指针：{0}",
        ["Could not switch pointers: {0}"] = "无法切换指针：{0}",
        ["Could not load tap sound: {0}"] = "无法加载点击音效：{0}",
        ["Could not play tap sound: {0}"] = "无法播放点击音效：{0}",
        ["Could not save tap sound: {0}"] = "无法保存点击音效设置：{0}",
        ["Could not save the language preference: {0}"] = "无法保存语言设置：{0}",
        ["Could not write automation state: {0}"] = "无法写入自动化状态：{0}",
        ["Unknown TinyHand style: {0}"] = "未知的 TinyHand 样式：{0}",
        ["Removed the style, but could not delete its PNG: {0}"] = "已移除样式，但无法删除 PNG 文件：{0}",
        ["Use a tinyhand:// command, settings, or --background."] = "请使用 tinyhand:// 命令、settings 或 --background。",
        ["Could not reach TinyHand: {0}"] = "无法连接到 TinyHand：{0}",
        ["Ignored an invalid TinyHand command."] = "已忽略无效的 TinyHand 命令。",
        ["Timed out reading a TinyHand command."] = "读取 TinyHand 命令超时。",
        ["TinyHand automation: {0}"] = "TinyHand 自动化：{0}",
        ["Could not display the overlay."] = "无法显示指针浮层。",
        ["Could not install the mouse hook."] = "无法启用鼠标钩子。",
        ["Could not install the keyboard hook."] = "无法启用键盘钩子。",
    };
}
