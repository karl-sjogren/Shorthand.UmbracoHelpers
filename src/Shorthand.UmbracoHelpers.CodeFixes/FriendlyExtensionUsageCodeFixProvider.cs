using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Shorthand.UmbracoHelpers.Analyzers;

namespace Shorthand.UmbracoHelpers.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(FriendlyExtensionUsageCodeFixProvider))]
[Shared]
public sealed class FriendlyExtensionUsageCodeFixProvider : CodeFixProvider {
    internal const string EquivalenceKey = FriendlyExtensionUsageAnalyzer.DiagnosticId;

    public override ImmutableArray<string> FixableDiagnosticIds { get; } = [FriendlyExtensionUsageAnalyzer.DiagnosticId];

    public override FixAllProvider GetFixAllProvider() {
        return FixAllProvider.Create(
            async (context, document, diagnostics) =>
                await FriendlyHelperFixer.FixAsync(document, diagnostics, context.CancellationToken).ConfigureAwait(false));
    }

    public override async Task RegisterCodeFixesAsync(CodeFixContext context) {
        foreach(var diagnostic in context.Diagnostics) {
            if(!diagnostic.Properties.TryGetValue(FriendlyExtensionUsageAnalyzer.HelperNameProperty, out var helperName) ||
                helperName is null) {
                continue;
            }

            var canFix = await FriendlyHelperFixer.CanFixAsync(context.Document, diagnostic, context.CancellationToken).ConfigureAwait(false);
            if(!canFix) {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create(
                    $"Use injected {helperName}",
                    cancellationToken => FriendlyHelperFixer.FixAsync(context.Document, [diagnostic], cancellationToken),
                    EquivalenceKey),
                diagnostic);
        }
    }
}
