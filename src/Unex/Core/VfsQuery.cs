using System.Text.RegularExpressions;

namespace Unex.Core;

public static class VfsQuery
{
    /// <summary>Immediate children of a VFS directory. Directories are suffixed with '/'.</summary>
    public static IEnumerable<string> ListDir(IEnumerable<VfsEntry> entries, string dir)
    {
        var prefix = string.IsNullOrEmpty(dir) ? "" : dir.TrimEnd('/') + "/";
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var e in entries)
        {
            if (!e.VfsPath.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var rest = e.VfsPath[prefix.Length..];
            if (rest.Length == 0) continue;

            var slash = rest.IndexOf('/');
            var child = slash < 0 ? rest : rest[..(slash + 1)];
            if (seen.Add(child)) yield return child;
        }
    }

    public static IEnumerable<VfsEntry> Search(
        IEnumerable<VfsEntry> entries, string pattern, bool regex, int limit)
    {
        Regex? rx = null;
        if (regex)
        {
            try { rx = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }
            catch (ArgumentException ex) { throw new UnexException($"invalid regex '{pattern}': {ex.Message}"); }
        }

        var yielded = 0;
        foreach (var e in entries)
        {
            if (yielded >= limit) break;
            var match = rx is not null
                ? rx.IsMatch(e.VfsPath)
                : e.VfsPath.Contains(pattern, StringComparison.OrdinalIgnoreCase);
            if (!match) continue;
            yielded++;
            yield return e;
        }
    }
}
