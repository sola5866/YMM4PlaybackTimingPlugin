using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;

const string HarmonyResource = "YMM4PlaybackTimingPlugin.Dependencies.0Harmony.dll";
const string MacArm64Helper = "exhelper_macos_arm64.dylib";
// CodeView RSDS stores the UTF-8 path after the signature, GUID and age.
const int CodeViewPathOffset = 24;

if (args is ["prepare-harmony", var source, var destination])
{
    var harmony = File.ReadAllBytes(source);
    using var image = new PEReader(new MemoryStream(harmony, writable: false));
    var headers = image.PEHeaders;
    if (headers.CorHeader is not { } corHeader
        || corHeader.Flags.HasFlag(CorFlags.StrongNameSigned)
        || corHeader.StrongNameSignatureDirectory.Size != 0
        || headers.PEHeader!.CertificateTableDirectory.Size != 0
        || headers.PEHeader.CheckSum != 0)
    {
        throw new InvalidDataException("Expected an unsigned managed Harmony assembly without a PE checksum.");
    }

    foreach (var entry in image.ReadDebugDirectory())
    {
        if (entry.Type != DebugDirectoryEntryType.CodeView)
        {
            continue;
        }

        var path = image.ReadCodeViewDebugDirectoryData(entry).Path;
        var name = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
        var field = harmony.AsSpan(entry.DataPointer + CodeViewPathOffset, entry.DataSize - CodeViewPathOffset);
        field.Clear();
        Encoding.UTF8.GetBytes(name, field[..^1]);
    }

    // MonoMod's macOS helper contains its build directory in LC_ID_DYLIB.
    // The plugin runs on Windows, where this Mach-O resource is never loaded.
    var helper = FindResource(harmony, image, MacArm64Helper);
    helper.Clear();

    VerifyAssembly(harmony, "prepared Harmony");
    using var output = File.Open(destination, FileMode.CreateNew, FileAccess.Write);
    output.Write(harmony);
    return;
}

if (args is ["verify-package", var package])
{
    const string PluginName = "YMM4PlaybackTimingPlugin.dll";
    var plugin = File.ReadAllBytes(Path.Combine(package, PluginName));
    VerifyAssembly(plugin, PluginName);
    using var image = new PEReader(new MemoryStream(plugin, writable: false));
    var core = FindResource(plugin, image, HarmonyResource)[sizeof(int)..].ToArray();
    VerifyAssembly(core, "embedded Harmony");

    foreach (var path in Directory.EnumerateFiles(package))
    {
        if (Path.GetFileName(path) != PluginName)
        {
            VerifyBuildPaths(File.ReadAllBytes(path), Path.GetFileName(path));
        }
    }
    Console.WriteLine("Verified release files and embedded Harmony for absolute build paths.");
    return;
}

throw new ArgumentException("Use prepare-harmony <input.dll> <output.dll> or verify-package <directory>.");

static Span<byte> FindResource(byte[] bytes, PEReader image, string name)
{
    var metadata = image.GetMetadataReader();
    var directory = image.PEHeaders.CorHeader!.ResourcesDirectory;
    if (!image.PEHeaders.TryGetDirectoryOffset(directory, out var baseOffset))
    {
        throw new InvalidDataException("The managed resources directory is missing.");
    }

    foreach (var handle in metadata.ManifestResources)
    {
        var resource = metadata.GetManifestResource(handle);
        if (resource.Implementation.IsNil && metadata.GetString(resource.Name) == name)
        {
            int offset = checked((int)resource.Offset);
            var remaining = bytes.AsSpan(baseOffset, directory.Size)[offset..];
            var length = BinaryPrimitives.ReadUInt32LittleEndian(remaining);
            return remaining[..checked(sizeof(int) + (int)length)];
        }
    }
    throw new InvalidDataException($"The embedded resource '{name}' is missing.");
}

static void VerifyAssembly(byte[] bytes, string label)
{
    using var image = new PEReader(new MemoryStream(bytes, writable: false));
    foreach (var entry in image.ReadDebugDirectory())
    {
        if (entry.Type == DebugDirectoryEntryType.EmbeddedPortablePdb
            || (entry.Type == DebugDirectoryEntryType.CodeView
                && image.ReadCodeViewDebugDirectoryData(entry).Path.IndexOfAny(['/', '\\', ':']) >= 0))
        {
            throw new InvalidDataException($"{label} contains a PDB path or embedded debug symbols.");
        }
    }
    VerifyBuildPaths(bytes, label);
}

static void VerifyBuildPaths(byte[] bytes, string label)
{
    if (bytes.Length == 0)
    {
        return;
    }

    var windowsPath = @"(?i)(?:[a-z]:[\\/](?![\\/])[\p{L}\p{N}_.-]|\\\\(?:\?\\UNC\\)?[\p{L}\p{N}_.-]+\\[\p{L}\p{N}_.-]+)";
    var buildHome = @"(?i)/(?:home|users|__w|workspace|workspaces|mnt/[a-z]/Users)/[\p{L}\p{N}_.-]";
    foreach (var text in new[]
    {
        Encoding.UTF8.GetString(bytes),
        Encoding.Unicode.GetString(bytes),
        Encoding.Unicode.GetString(bytes.AsSpan(1)),
    })
    {
        if (Regex.IsMatch(text, windowsPath) || Regex.IsMatch(text, buildHome))
        {
            throw new InvalidDataException($"{label} contains an absolute build path.");
        }

        var normalized = text.Replace('\\', '/');
        foreach (var variable in new[] { "GITHUB_WORKSPACE", "RUNNER_TEMP", "YMM4_DIR" })
        {
            var root = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(root)
                && normalized.Contains(root.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"{label} contains the absolute path of {variable}.");
            }
        }
    }
}
