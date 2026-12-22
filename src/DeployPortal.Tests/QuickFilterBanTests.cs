using System.Text.RegularExpressions;
using NUnit.Framework;

namespace DeployPortal.Tests;

/// <summary>
/// Owner rule (hard ban): never put a "quick filter" — a single free-text search box above a grid
/// that silently searches one default column. Tables must use the column filter or the advanced
/// filter dialog, always naming the column and the condition ("Name contains", "Status is").
///
/// This is a static guard over the .razor sources so the ban survives refactors and new pages.
/// It deliberately does NOT flag per-column/advanced FilterFunc filters (e.g. Packages.razor),
/// which are the approved pattern. It flags a MudTextField/MudInput whose Placeholder markets it
/// as a search/find/quick-filter box.
/// </summary>
[TestFixture]
public class QuickFilterBanTests
{
    // Placeholders that advertise a quick-filter box. Case-insensitive, matches the start of the word
    // so "Search packages", "Filter…", "Find a deployment", "Quick filter" are all caught.
    private static readonly Regex QuickFilterPlaceholder = new(
        "Placeholder\\s*=\\s*\"\\s*(search|filter|find|quick\\s*filter)\\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string FindPortalComponentsDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "DeployPortal", "Components");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        Assert.Fail("Could not locate src/DeployPortal/Components from the test output directory.");
        return ""; // unreachable
    }

    [Test]
    public void NoRazorFile_DeclaresAQuickFilterSearchBox()
    {
        var componentsDir = FindPortalComponentsDir();
        var razorFiles = Directory.EnumerateFiles(componentsDir, "*.razor", SearchOption.AllDirectories);

        var offenders = new List<string>();
        foreach (var file in razorFiles)
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (QuickFilterPlaceholder.IsMatch(lines[i]))
                {
                    offenders.Add($"{Path.GetFileName(file)}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        Assert.That(offenders, Is.Empty,
            "Quick-filter search boxes are banned (owner rule). Use a column filter or the advanced " +
            "filter dialog, always naming the column and condition. Offending lines:\n" +
            string.Join("\n", offenders));
    }
}
