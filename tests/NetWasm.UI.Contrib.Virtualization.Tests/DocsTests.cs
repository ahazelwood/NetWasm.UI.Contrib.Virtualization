using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace NetWasm.UI.Contrib.Virtualization.Tests;

/// <summary>
/// The documentation against the code: every sample is in a file that compiles, docs/options.md has every public member
/// with its real default, and links between the pages lead somewhere.
/// </summary>
public class DocsTests
{
    private static readonly string Root = FindRoot();

    private static readonly string[] Pages =
    [
        Path.Combine(Root, "README.md"),
        Path.Combine(Root, "llms.txt"),
        .. Directory.GetFiles(Path.Combine(Root, "docs"), "*.md"),
        .. Directory.GetFiles(Path.Combine(Root, "skills"), "*.md", SearchOption.AllDirectories),
    ];

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "global.json")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("The tests run outside the repository.");
    }

    private static string Name(string page) => Path.GetRelativePath(Root, page).Replace('\\', '/');

    /// <summary>The code without indentation, blank lines and usings, which a sample and its file may have differently.</summary>
    private static string Plain(string code) => string.Join('\n', code.Split('\n')
        .Select(l => l.Trim())
        .Where(l => l.Length > 0 && !Regex.IsMatch(l, @"^using [\w.]+;$|^using static ")));

    private static string Sources(string pattern) => string.Join('\n', Directory
        .GetFiles(Path.Combine(Root, "tests", "NetWasm.UI.Contrib.Virtualization.Tests"), pattern)
        .Where(f => Path.GetFileName(f) != "DocsTests.cs")
        .Select(f => Plain(File.ReadAllText(f))));

    [Theory]
    [InlineData("csharp", "Docs*.cs")]
    [InlineData("razor", "Docs*.nwui")]
    public void Every_sample_is_in_a_file_that_compiles(string language, string files)
    {
        var sources = Sources(files);
        var samples = 0;
        foreach (var page in Pages)
        {
            var text = File.ReadAllText(page).Replace("\r\n", "\n");
            foreach (Match block in Regex.Matches(text, @"^[ ]*```" + language + @"\n(.*?)^[ ]*```", RegexOptions.Singleline | RegexOptions.Multiline))
            {
                samples++;
                Assert.True(sources.Contains(Plain(block.Groups[1].Value)), $"{Name(page)}: not in any {files}:\n{block.Groups[1].Value}");
            }
        }

        Assert.True(samples >= 5, $"only {samples} {language} samples found");
    }

    private static string Section(string heading)
    {
        var text = File.ReadAllText(Path.Combine(Root, "docs", "options.md")).Replace("\r\n", "\n");
        var match = Regex.Match(text, "^##+ " + Regex.Escape(heading) + @"\n(.*?)(?=^##+ |\z)", RegexOptions.Singleline | RegexOptions.Multiline);
        Assert.True(match.Success, $"docs/options.md has no section {heading}");
        return match.Groups[1].Value;
    }

    [Fact]
    public void The_options_page_has_every_public_type_and_member()
    {
        const BindingFlags own = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        string[] equality = ["Equals", "GetHashCode", "ToString"];
        var missing = new List<string>();
        foreach (var type in typeof(VirtualList<>).Assembly.GetExportedTypes())
        {
            var name = type.Name.Split('`')[0];
            if (type.IsEnum)
            {
                var row = Section("Choices").Split('\n').FirstOrDefault(l => l.StartsWith($"| `{name}` |", StringComparison.Ordinal)) ?? string.Empty;
                missing.AddRange(Enum.GetNames(type).Where(v => !row.Contains($"`{v}`")).Select(v => $"{name}.{v}"));
                continue;
            }

            var section = Section(name + (type.IsGenericType && !type.IsNested ? "<T>" : string.Empty));
            if (typeof(Delegate).IsAssignableFrom(type))
            {
                continue;
            }

            missing.AddRange(type.GetMembers(own)
                .Where(m => m is PropertyInfo or MethodInfo { IsSpecialName: false } && !equality.Contains(m.Name))
                .Where(m => !Regex.IsMatch(section, $@"^\| `{m.Name}(\(.*?\))?` \|", RegexOptions.Multiline))
                .Select(m => $"{name}.{m.Name}")
                .Except(["VirtualList.Build", "VirtualGrid.Build", "VirtualMasonry.Build"]));
        }

        Assert.True(missing.Count == 0, "docs/options.md lacks " + string.Join(", ", missing));
    }

    public static TheoryData<object> Components => new() { new VirtualList<string>(), new VirtualGrid<string>(), new VirtualMasonry<string>() };

    [Theory]
    [MemberData(nameof(Components))]
    public void The_options_page_has_the_real_defaults(object component)
    {
        var type = component.GetType();
        var section = Section(type.Name.Split('`')[0] + "<T>");
        foreach (var option in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(p => p.SetMethod is { IsPublic: true }))
        {
            var value = option.GetValue(component) switch
            {
                null => "–",
                bool b => b ? "`true`" : "`false`",
                var v => "`" + Convert.ToString(v, CultureInfo.InvariantCulture) + "`",
            };
            Assert.Contains($"| `{option.Name}` | {value} |", section);
        }
    }

    [Fact]
    public void Links_between_the_pages_lead_somewhere()
    {
        const string repo = "https://github.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/";
        const string raw = "https://raw.githubusercontent.com/ahazelwood/NetWasm.UI.Contrib.Virtualization/main/";
        var broken = new List<string>();
        foreach (var page in Pages)
        {
            foreach (Match link in Regex.Matches(File.ReadAllText(page), @"\]\(([^)\s]+)\)"))
            {
                var target = link.Groups[1].Value;
                var parts = target.Split('#');
                string file;
                if (Regex.Match(target, "^" + Regex.Escape(repo) + "(blob|tree)/main/([^#]+)") is { Success: true } own)
                {
                    file = Path.Combine(Root, own.Groups[2].Value);
                }
                else if (target.StartsWith(raw, StringComparison.Ordinal))
                {
                    file = Path.Combine(Root, parts[0][raw.Length..]);
                }
                else if (target.Contains("://"))
                {
                    continue;
                }
                else
                {
                    file = parts[0].Length == 0 ? page : Path.Combine(Path.GetDirectoryName(page)!, parts[0]);
                }

                if (!File.Exists(file) && !Directory.Exists(file))
                {
                    broken.Add($"{Name(page)}: {target}");
                }
                else if (parts.Length > 1 && !Regex.Matches(File.ReadAllText(file), "^#+ (.+?)\r?$", RegexOptions.Multiline)
                    .Any(h => Regex.Replace(h.Groups[1].Value.ToLowerInvariant(), @"[^\w\- ]", string.Empty).Replace(' ', '-') == parts[1]))
                {
                    broken.Add($"{Name(page)}: no heading for {target}");
                }
            }
        }

        Assert.True(broken.Count == 0, string.Join("\n", broken));
    }
}
