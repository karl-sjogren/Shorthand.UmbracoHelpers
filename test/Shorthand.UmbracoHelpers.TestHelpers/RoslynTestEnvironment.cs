using System.Collections.Immutable;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;

namespace Shorthand.UmbracoHelpers.TestHelpers;

/// <summary>
/// Shared setup for analyzer and code fix tests.
/// </summary>
public static class RoslynTestEnvironment {
    /// <summary>
    /// A global analyzer config that sets the package's opt-out MSBuild property.
    /// </summary>
    public const string DisableAnalyzerGlobalConfig = """
        is_global = true
        build_property.DisableShorthandUmbracoHelpersBannedSymbols = true
        """;

    // Code fixes format their output according to the consumer's .editorconfig.
    private const string _editorConfig = """
        root = true

        [*.cs]
        csharp_new_line_before_open_brace = none

        """;

    private static readonly Lazy<ImmutableArray<MetadataReference>> _references = new(CreateReferences);

    /// <summary>
    /// The runtime, ASP.NET Core and Umbraco assemblies the test process runs with, so test
    /// sources compile against the Umbraco variant being built.
    /// </summary>
    public static ImmutableArray<MetadataReference> References => _references.Value;

    /// <summary>
    /// Creates an .editorconfig matching the repository style and the line endings of
    /// <paramref name="source"/>, since raw string literals take the test file's line endings.
    /// </summary>
    public static string CreateEditorConfig(string source) {
        var endOfLine = source.Contains("\r\n", StringComparison.Ordinal) ? "crlf" : "lf";
        return _editorConfig + $"end_of_line = {endOfLine}\n";
    }

    private static ImmutableArray<MetadataReference> CreateReferences() {
        var paths = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

        var references = ImmutableArray.CreateBuilder<MetadataReference>();
        foreach(var path in paths) {
            if(IsManagedAssembly(path)) {
                references.Add(MetadataReference.CreateFromFile(path));
            }
        }

        return references.ToImmutable();
    }

    private static bool IsManagedAssembly(string path) {
        try {
            using var stream = File.OpenRead(path);
            using var reader = new PEReader(stream);
            return reader.HasMetadata;
        } catch(BadImageFormatException) {
            return false;
        }
    }
}
