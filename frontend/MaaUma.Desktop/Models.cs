using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaaUma.Desktop;

internal sealed record ProjectInterface(int InterfaceVersion, string Name, string Version, List<TaskDefinition> Task,
    Dictionary<string, OptionDefinition> Option);
internal sealed record TaskDefinition(string Name, string Entry, string? Label, string? Description, List<string>? Option)
{
    public string Title => Label ?? Name;
    public bool IsTest => Name.StartsWith("临时测试：", StringComparison.Ordinal);
}
internal sealed record OptionDefinition(string? Type, string? Label, string? Description, string? DefaultCase, List<Choice> Cases)
{
    public Choice Choose(string? value) => Cases.Find(c => c.Name == value) ?? Cases.Find(c => c.Name == DefaultCase) ?? Cases[0];
}
internal sealed record Choice(string Name, string? Label, List<string>? Option)
{
    public string Title => Label ?? Name;
}
internal sealed record Device(string? Name, string AdbPath, string Address, ulong? ScreencapMethods = null,
    ulong? InputMethods = null, JsonElement? Config = null);
internal sealed record TaskSelection(string Name, Dictionary<string, string> Options);
internal sealed record CompletionActions(bool ReturnHome = false, bool CloseGame = false, bool CloseEmulator = false, bool CloseFrontend = false)
{
    [JsonIgnore] public string Summary => string.Join(" · ", new[] { ReturnHome ? "返回主屏幕" : null, CloseGame ? "退出游戏" : null,
        CloseEmulator ? "退出模拟器" : null, CloseFrontend ? "退出 MaaUma" : null }.OfType<string>());
    [JsonIgnore] public bool IsEmpty => !ReturnHome && !CloseGame && !CloseEmulator && !CloseFrontend;
}
internal sealed record Request(string Operation, Device? Device = null, string? AdbPath = null, TaskSelection[]? Tasks = null, CompletionActions? Completion = null);
internal sealed record EngineResult(string Status, string? Message, Device[]? Devices);
internal sealed record EngineLog(string Message, string Level, bool ShowInProgress)
{
    internal static EngineLog Read(JsonElement record) => new(record.GetProperty("message").GetString()!,
        record.GetProperty("level").GetString()!, record.TryGetProperty("scope", out var scope) &&
        scope.ValueKind == JsonValueKind.String && scope.ValueEquals("task"));
}
internal sealed record LogLine(string Time, string Message, string Level);

internal sealed class Preferences
{
    public string Mode { get; set; } = "system";
    public string Accent { get; set; } = "#3989DF";
    public Device? Device { get; set; }
    public CompletionActions Completion { get; set; } = new();
    public List<string> Order { get; set; } = [];
    public HashSet<string> Enabled { get; set; } = [];
    public Dictionary<string, Dictionary<string, string>> Options { get; set; } = [];
}

internal static class Storage
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
    internal static readonly string Root = AppContext.BaseDirectory;
    private static readonly string SettingsPath = Path.Combine(Root, "config", "maauma-preview.json");

    internal static ProjectInterface LoadInterface(string? root = null)
    {
        var value = Read<ProjectInterface>(Path.Combine(root ?? Root, "interface.json"));
        if (value.InterfaceVersion != 2 || value.Task.Count == 0 ||
            value.Task.Any(task => string.IsNullOrWhiteSpace(task.Name) || string.IsNullOrWhiteSpace(task.Entry)) ||
            value.Task.Select(task => task.Name).Distinct().Count() != value.Task.Count || value.Option.Values.Any(
            option => option.Type != "input" && (option.Type is not (null or "switch" or "select") || option.Cases is not { Count: > 0 })))
            throw new InvalidDataException("当前预览版不支持这份任务配置。请重新解压预览包。");
        return value;
    }

    internal static (Preferences Preferences, string? Warning) LoadPreferences()
    {
        if (!File.Exists(SettingsPath)) return (new(), null);
        try
        {
            var preferences = Read<Preferences>(SettingsPath);
            if (preferences.Order is null || preferences.Enabled is null || preferences.Options is null ||
                preferences.Options.Values.Any(value => value is null))
                throw new JsonException("缺少必要的配置字段。");
            return (preferences, null);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return (new(), "无法读取预览版配置，本次使用默认值。为保留原文件，配置保存已停用。" );
        }
    }

    internal static void Save(Preferences value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        var temp = SettingsPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, new JsonSerializerOptions(Json) { WriteIndented = true }));
        File.Move(temp, SettingsPath, true);
    }

    private static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json)
        ?? throw new JsonException("配置文件为空。");
}
