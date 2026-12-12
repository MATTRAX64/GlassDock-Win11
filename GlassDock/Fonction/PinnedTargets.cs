using System.IO;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace GlassDock;

public partial class MainWindow
{
    private static readonly Regex VersionDirectory = new(@"^(?<prefix>(?:app|version|v)[-_]?)?(?<number>[0-9]+(?:\.[0-9]+){1,3})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private long nextPinnedRefresh;

    private void RefreshPinnedTargets()
    {
        // Chaque raccourci est relu par Windows ici : toutes les 2 minutes suffit
        // (un lancement vérifie de toute façon sa propre cible), au lieu de toutes les 15 s.
        nextPinnedRefresh = Environment.TickCount64 + 120000;
        using var stallScope = Stall.Step("raccourcis");
        foreach (var item in AllItems(items).Where(item => item.Children is null))
            RefreshPinnedTarget(item);
    }

    private string RefreshPinnedTarget(DockItem item)
    {
        var path = item.Path;
        var shortcut = path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
        if (shortcut)
        {
            if (!File.Exists(path)) return path;
            shortcutTargets.Remove(path);
            shortcutIcons.Remove(path);
            path = ResolvePath(path);
            if (File.Exists(path)) return item.Path;
        }
        // A shortcut can carry arguments and its own working directory.
        var application = shortcut ? null : RegisteredPackageApplication(path);
        var replacement = application ?? CurrentVersionExecutable(path);
        if (string.Equals(replacement, path, StringComparison.OrdinalIgnoreCase))
            return shortcut ? item.Path : path;

        if (shortcut)
        {
            // Keep the installed shortcut (and its arguments) intact.
            shortcutTargets[item.Path] = replacement;
            shortcutIcons[item.Path] = replacement;
            return replacement;
        }
        item.Path = replacement;
        if (application is not null) RepairPackageIcon(item);
        PersistDock();
        runningSignature = "";
        return replacement;
    }

    internal static string? RegisteredPackageApplication(string path)
    {
        const string windowsApps = @"\WindowsApps\";
        if (!Path.IsPathFullyQualified(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        var root = path.IndexOf(windowsApps, StringComparison.OrdinalIgnoreCase);
        if (root < 0) return null;
        var packageStart = root + windowsApps.Length;
        var executableStart = path.IndexOf('\\', packageStart);
        if (executableStart < 0) return null;

        // Package full names contain name, version, architecture, resource ID, and publisher ID.
        var parts = path[packageStart..executableStart].Split('_');
        if (parts.Length != 5 || !Version.TryParse(parts[1], out _)) return null;
        var family = parts[0] + "_" + parts[4];
        var executable = path[(executableStart + 1)..];
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var package in PackageIconsNative.RegisteredPackageDirectories(family))
        {
            try
            {
                var manifest = XDocument.Load(Path.Combine(package, "AppxManifest.xml"));
                if (manifest.Root is not { } entry) continue;
                var ns = entry.Name.Namespace;
                foreach (var app in entry.Elements(ns + "Applications").Elements(ns + "Application"))
                {
                    var target = ((string?)app.Attribute("Executable"))?.Replace('/', '\\');
                    if (string.Equals(target, executable, StringComparison.OrdinalIgnoreCase) &&
                        (string?)app.Attribute("Id") is { Length: > 0 } id)
                        ids.Add(id);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
            {
                System.Diagnostics.Trace.TraceWarning("GlassDock package manifest: {0}", ex.Message);
            }
        }
        return ids.Count == 1 ? WindowsAppsFolder + family + "!" + ids.Single() : null;
    }

    internal static string CurrentVersionExecutable(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return path;
        try
        {
            for (var folder = Path.GetDirectoryName(path); folder is not null; folder = Path.GetDirectoryName(folder))
            {
                var old = VersionDirectory.Match(Path.GetFileName(folder));
                var root = Path.GetDirectoryName(folder);
                if (!old.Success || root is null || !Directory.Exists(root)) continue;

                var relativeFile = Path.GetRelativePath(folder, path);
                var version = Version.Parse(old.Groups["number"].Value);
                var bestPath = path;
                foreach (var candidate in Directory.EnumerateDirectories(root))
                {
                    var match = VersionDirectory.Match(Path.GetFileName(candidate));
                    if (!match.Success || !string.Equals(match.Groups["prefix"].Value, old.Groups["prefix"].Value, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!Version.TryParse(match.Groups["number"].Value, out var current) || current <= version) continue;
                    var executable = Path.Combine(candidate, relativeFile);
                    if (!File.Exists(executable)) continue;
                    bestPath = executable;
                    version = current;
                }
                return bestPath;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or FormatException or OverflowException)
        {
            System.Diagnostics.Trace.TraceWarning("GlassDock pinned path: {0}", ex.Message);
        }
        return path;
    }
}
