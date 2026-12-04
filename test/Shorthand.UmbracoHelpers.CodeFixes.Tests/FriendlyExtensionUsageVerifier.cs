using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using Shorthand.UmbracoHelpers.Analyzers;
using Shorthand.UmbracoHelpers.TestHelpers;

namespace Shorthand.UmbracoHelpers.CodeFixes.Tests;

internal static class FriendlyExtensionUsageVerifier {
    public static Task VerifyCodeFixAsync(string source, string fixedSource, int? iterations = null) {
        var test = CreateTest(source, fixedSource);
        if(iterations is not null) {
            test.NumberOfFixAllIterations = iterations;
        }

        return test.RunAsync(TestCancellationToken);
    }

    /// <summary>
    /// Verifies the diagnostics of a source where no code fix is offered.
    /// </summary>
    public static Task VerifyNoCodeFixAsync(string source) {
        return CreateTest(source, source).RunAsync(TestCancellationToken);
    }

    private static CSharpCodeFixTest<FriendlyExtensionUsageAnalyzer, FriendlyExtensionUsageCodeFixProvider, DefaultVerifier> CreateTest(
            string source,
            string fixedSource) {
        var test = new CSharpCodeFixTest<FriendlyExtensionUsageAnalyzer, FriendlyExtensionUsageCodeFixProvider, DefaultVerifier> {
            TestCode = source,
            FixedCode = fixedSource,
            ReferenceAssemblies = new ReferenceAssemblies("net"),
        };

        test.TestState.AdditionalReferences.AddRange(RoslynTestEnvironment.References);
        test.TestState.AnalyzerConfigFiles.Add(("/.editorconfig", RoslynTestEnvironment.CreateEditorConfig(source)));
        return test;
    }
}
