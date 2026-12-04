using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using Shorthand.UmbracoHelpers.TestHelpers;

namespace Shorthand.UmbracoHelpers.Analyzers.Tests;

internal static class FriendlyExtensionUsageVerifier {
    public static Task VerifyAnalyzerAsync(string source, params DiagnosticResult[] expected) {
        return VerifyAnalyzerAsync(source, disabled: false, expected);
    }

    public static Task VerifyAnalyzerAsync(string source, bool disabled, params DiagnosticResult[] expected) {
        var test = new CSharpAnalyzerTest<FriendlyExtensionUsageAnalyzer, DefaultVerifier> {
            TestCode = source,
            ReferenceAssemblies = new ReferenceAssemblies("net"),
        };

        test.TestState.AdditionalReferences.AddRange(RoslynTestEnvironment.References);
        test.ExpectedDiagnostics.AddRange(expected);
        if(disabled) {
            test.TestState.AnalyzerConfigFiles.Add(("/.globalconfig", RoslynTestEnvironment.DisableAnalyzerGlobalConfig));
        }

        return test.RunAsync(TestCancellationToken);
    }
}
