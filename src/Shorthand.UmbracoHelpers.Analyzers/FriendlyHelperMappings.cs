using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Shorthand.UmbracoHelpers.Analyzers;

internal static class FriendlyHelperMappings {
    public const string HelperInterfaceNamespace = "Shorthand.UmbracoHelpers";

    /// <summary>
    /// Maps the metadata name of each Umbraco friendly extension class to the simple name of the
    /// helper interface that replaces it.
    /// </summary>
    public static ImmutableDictionary<string, string> ExtensionToHelper { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal) {
            ["Umbraco.Extensions.FriendlyPublishedContentExtensions"] = "IFriendlyPublishedContentHelper",
            ["Umbraco.Extensions.FriendlyPublishedElementExtensions"] = "IFriendlyPublishedElementHelper",
            ["Umbraco.Extensions.FriendlyImageCropperTemplateExtensions"] = "IFriendlyImageCropperTemplateHelper",
            ["Umbraco.Extensions.FriendlyUrlHelperExtensions"] = "IFriendlyUrlHelper",
        }.ToImmutableDictionary(StringComparer.Ordinal);

    public static string GetHelperMetadataName(string helperName) => $"{HelperInterfaceNamespace}.{helperName}";

    /// <summary>
    /// Resolves the extension classes that exist in the compilation, keyed by symbol.
    /// </summary>
    public static ImmutableDictionary<INamedTypeSymbol, string> ResolveExtensionTypes(Compilation compilation) {
        var builder = ImmutableDictionary.CreateBuilder<INamedTypeSymbol, string>(SymbolEqualityComparer.Default);
        foreach(var pair in ExtensionToHelper) {
            var type = compilation.GetTypeByMetadataName(pair.Key);
            if(type is not null) {
                builder[type] = pair.Value;
            }
        }

        return builder.ToImmutable();
    }
}
