using System.Text.RegularExpressions;
using Shouldly;

namespace ArchitectureTests.Layers;

// 時間相關的慣例（AGENTS.md「Core 不變條件」）：
// 「現在」一律來自 IDateTimeProvider；API 回應的時間欄位一律帶時區（DateTimeOffset）
public class DateTimeRulesTests : BaseTest
{
    // 唯一允許直接讀系統時鐘的地方
    private const string DateTimeProviderFile = "DateTimeProvider.cs";

    private static readonly Regex SystemClock = new(
        @"\b(DateTime|DateTimeOffset)\s*\.\s*(Now|UtcNow|Today)\b", RegexOptions.Compiled);

    [Fact]
    public void 產品程式碼不直接讀系統時鐘_現在一律來自IDateTimeProvider()
    {
        string srcRoot = Path.Combine(FindRepoRoot(), "src", "MeetingRoomSchedule.Api");

        var violations = Directory
            .EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && Path.GetFileName(f) != DateTimeProviderFile)
            .SelectMany(f => File.ReadLines(f)
                .Select((line, i) => (File: f, Line: i + 1, Text: line))
                .Where(x => !x.Text.TrimStart().StartsWith("//", StringComparison.Ordinal) && SystemClock.IsMatch(x.Text))
                .Select(x => $"{Path.GetRelativePath(srcRoot, x.File)}:{x.Line}: {x.Text.Trim()}"))
            .ToList();

        violations.ShouldBeEmpty();
    }

    [Fact]
    public void API回應型別的時間欄位不得使用DateTime_一律用DateTimeOffset()
    {
        // 回應型別的命名慣例：Features 底下以 Response 開頭的巢狀型別
        var violations = WebApiAssembly.GetTypes()
            .Where(t => t.Namespace?.Contains(".Features") == true && t.Name.StartsWith("Response", StringComparison.Ordinal))
            .SelectMany(t => t.GetProperties()
                .Where(p => ContainsDateTime(p.PropertyType))
                .Select(p => $"{t.FullName}.{p.Name} : {p.PropertyType.Name}"))
            .ToList();

        violations.ShouldBeEmpty();
    }

    // 含 DateTime、DateTime?、List<DateTime> 等泛型參數
    private static bool ContainsDateTime(Type type) =>
        type == typeof(DateTime)
        || type.IsGenericType && type.GetGenericArguments().Any(ContainsDateTime);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !dir.GetFiles("*.slnx").Any())
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("找不到方案根目錄（*.slnx）");
    }
}
