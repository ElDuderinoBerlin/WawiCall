using System.Collections.Immutable;
using System.Reflection;
using System.Security.Cryptography;
using WawiCallPro.Interfaces.Plugins;

namespace WawiCallPro.Utilities.Plugins;

public interface IPluginTrust
{
    IReadOnlySet<string> GetAllowedTokens();
    /// <summary>Verifies the package and holds its files open against writes until the caller disposes the lease.</summary>
    IDisposable OpenPackage(string directory, string packageRoot);
}
/// <summary>Checks deployed files against the hashes embedded in the application assembly.</summary>
public sealed class PluginTrust : IPluginTrust
{
    private readonly IReadOnlyDictionary<string, string> _hashes;

    public PluginTrust(Assembly hostAssembly)
    {
        using var manifest = hostAssembly.GetManifestResourceStream("WawiCallPro.PluginIntegrity");
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (manifest is not null)
        {
            using var reader = new StreamReader(manifest);
            while (reader.ReadLine() is { } line)
            {
                var fields = line.Split('|');
                if (fields.Length != 2 || fields[1].Length != 64 || !hashes.TryAdd(fields[0].Replace('\\', '/'), fields[1]))
                    throw new PluginRuntimeException();
            }
        }
        _hashes = hashes;
    }

    internal PluginTrust(IReadOnlyDictionary<string, string> hashes) => _hashes = new Dictionary<string, string>(hashes, StringComparer.OrdinalIgnoreCase);

    public IReadOnlySet<string> GetAllowedTokens()
    {
        var token = typeof(IWawiCallPlugin).Assembly.GetName().GetPublicKeyToken();
        if (token is not { Length: 8 }) throw new PluginRuntimeException();
        return ImmutableHashSet.Create(StringComparer.Ordinal, Convert.ToHexString(token).ToLowerInvariant());
    }

    public IDisposable OpenPackage(string directory, string packageRoot)
    {
        var package = new PackageLease();
        try
        {
            var folder = new DirectoryInfo(directory);
            var prefix = $"{packageRoot}/{folder.Name}/";
            var expected = _hashes.Count(entry => entry.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            if (expected == 0 || !_hashes.ContainsKey(prefix + folder.Name + ".dll")) throw new PluginRuntimeException();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var entries = new Stack<DirectoryInfo>();
            entries.Push(folder);
            while (entries.TryPop(out var current))
            {
                if ((current.Attributes & FileAttributes.ReparsePoint) != 0) throw new PluginRuntimeException();
                foreach (var entry in current.EnumerateFileSystemInfos())
                {
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) throw new PluginRuntimeException();
                    if (entry is DirectoryInfo child) { entries.Push(child); continue; }
                    if (entry.Extension.Equals(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
                    var relative = Path.GetRelativePath(folder.FullName, entry.FullName).Replace('\\', '/');
                    if (!seen.Add(relative) || !_hashes.TryGetValue(prefix + relative, out var hash)) throw new PluginRuntimeException();
                    var stream = new FileStream(entry.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
                    package.Files.Add(stream);
                    if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(hash, StringComparison.OrdinalIgnoreCase))
                        throw new PluginRuntimeException();
                }
            }
            if (package.Files.Count != expected) throw new PluginRuntimeException();
            return package;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PluginRuntimeException)
        {
            package.Dispose();
            throw new PluginRuntimeException();
        }
    }

    private sealed class PackageLease : IDisposable
    {
        internal List<FileStream> Files { get; } = [];
        public void Dispose()
        {
            foreach (var file in Files) file.Dispose();
            Files.Clear();
        }
    }
}
