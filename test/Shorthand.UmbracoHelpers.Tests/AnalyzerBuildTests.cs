using System.Diagnostics;
using System.IO.Compression;
using System.Xml.Linq;

namespace Shorthand.UmbracoHelpers.Tests;

/// <summary>
/// End-to-end tests that shell out to <c>dotnet build</c>/<c>dotnet pack</c> to verify that the
/// analyzer behaves correctly in a real build and that the NuGet package is assembled correctly.
/// These are slow and require the solution to have been restored for the current Umbraco variant.
/// </summary>
public class AnalyzerBuildTests {
#if UMBRACO_17
    private const string _umbracoMajor = "17";
#elif UMBRACO_18
    private const string _umbracoMajor = "18";
#else
    private const string _umbracoMajor = "19";
#endif

    [Fact]
    public async Task AnalyzerReportsUsageUnlessDisabledAsync() {
        // Arrange
        var project = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "BuildFixtures", "Direct", "Direct.csproj"));

        // Act
        // Build enabled -> disabled -> enabled again to make sure toggling the opt-out property
        // isn't masked by incremental build state left over from a previous build.
        var enabled = await BuildAsync(project, disabled: false);
        var disabled = await BuildAsync(project, disabled: true);
        var reenabled = await BuildAsync(project, disabled: false);

        // Assert
        AssertReported(enabled);

        disabled.ExitCode.ShouldBe(0, disabled.Output);
        disabled.Output.ShouldNotContain("SUH0001");

        AssertReported(reenabled);
    }

    [Fact]
    public async Task PackageContainsAnalyzersAndBuildAssetsAsync() {
        // Arrange
        var project = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src",
            "Shorthand.UmbracoHelpers", "Shorthand.UmbracoHelpers.csproj"));

        var outputDirectory = Path.Combine(Path.GetTempPath(), $"ShorthandUmbracoHelpersPackTest-{Guid.NewGuid():N}");
        Directory.CreateDirectory(outputDirectory);

        try {
            // Act
            // Use a unique version so the consumer restores below can never pick up a cached package.
            var packageVersion = $"{_umbracoMajor}.0.0-buildtest.{Guid.NewGuid():N}";

            var result = await RunDotnetAsync(
                "pack", project, "--configuration", "Debug", "--no-restore", "--nologo", "-v:q",
                $"-p:UmbracoMajorVersion={_umbracoMajor}", $"-p:PackageVersion={packageVersion}", "-o", outputDirectory);

            // Assert
            result.ExitCode.ShouldBe(0, result.Output);

            using var stream = File.OpenRead(Path.Combine(outputDirectory, $"Shorthand.UmbracoHelpers.{packageVersion}.nupkg"));
            using var archive = new ZipArchive(stream);

            // Package layout: build targets and analyzer DLLs are included, the old banned symbols list is not.
            archive.GetEntry("buildTransitive/Shorthand.UmbracoHelpers.targets").ShouldNotBeNull();
            archive.GetEntry("buildTransitive/BannedSymbols.Shorthand.UmbracoHelpers.txt").ShouldBeNull();
            archive.GetEntry("analyzers/dotnet/cs/Shorthand.UmbracoHelpers.Analyzers.dll").ShouldNotBeNull();
            archive.GetEntry("analyzers/dotnet/cs/Shorthand.UmbracoHelpers.CodeFixes.dll").ShouldNotBeNull();

            // Nuspec metadata: id and version.
            var nuspec = archive.GetEntry("Shorthand.UmbracoHelpers.nuspec").ShouldNotBeNull();
            await using var nuspecStream = await nuspec.OpenAsync(TestCancellationToken);
            var document = await XDocument.LoadAsync(nuspecStream, LoadOptions.None, TestCancellationToken);

            XNamespace ns = document.Root!.Name.Namespace;
            var metadata = document.Root.Element(ns + "metadata").ShouldNotBeNull();

            metadata.Element(ns + "id")!.Value.ShouldBe("Shorthand.UmbracoHelpers");
            metadata.Element(ns + "version")!.Value.ShouldBe(packageVersion);

            // Nuspec dependencies: the Umbraco dependency is restricted to this variant's major version.
            var targetFramework = _umbracoMajor == "19" ? "net11.0" : "net10.0";

            var group = metadata.Element(ns + "dependencies")!.Elements(ns + "group")
                .Single(item => (string?)item.Attribute("targetFramework") == targetFramework);
            var dependency = group.Elements(ns + "dependency")
                .Single(item => (string?)item.Attribute("id") == "Umbraco.Cms.Web.Common");

            var expectedRange = _umbracoMajor switch {
                "17" => "[17.0.0, 18.0.0)",
                "18" => "[18.0.0, 19.0.0)",
                _ => "[19.0.0-rc3, 19.0.0)",
            };
            ((string?)dependency.Attribute("version")).ShouldBe(expectedRange);

            // A consumer on the matching Umbraco major restores and builds, and the analyzer
            // from the package reports SUH0001 (as a warning, see RestoreConsumerAsync).
            var matchingVersion = _umbracoMajor == "19" ? "19.0.0-rc3" : $"{_umbracoMajor}.0.0";
            var matching = await RestoreConsumerAsync(outputDirectory, packageVersion, matchingVersion, targetFramework);

            matching.ExitCode.ShouldBe(0, matching.Output);
            matching.Output.ShouldContain("SUH0001");

            // A consumer on a different Umbraco major must fail to restore because of the
            // dependency range (downgrade, out-of-range or conflicting dependency).
            var otherVersion = _umbracoMajor == "17" ? "18.0.0" : "17.0.0";
            var mismatched = await RestoreConsumerAsync(outputDirectory, packageVersion, otherVersion, targetFramework);

            mismatched.ExitCode.ShouldNotBe(0, mismatched.Output);
            (mismatched.Output.Contains("NU1605", StringComparison.Ordinal) ||
                mismatched.Output.Contains("NU1608", StringComparison.Ordinal) ||
                mismatched.Output.Contains("NU1107", StringComparison.Ordinal)).ShouldBeTrue(mismatched.Output);
        } finally {
            Directory.Delete(outputDirectory, recursive: true);
        }
    }

    /// <summary>
    /// Asserts that the build failed with SUH0001 reported for every kind of friendly extension class.
    /// </summary>
    private static void AssertReported((int ExitCode, string Output) result) {
        result.ExitCode.ShouldNotBe(0);
        result.Output.ShouldContain("SUH0001");

        result.Output.ShouldContain("FriendlyImageCropperTemplateExtensions");
        result.Output.ShouldContain("FriendlyPublishedContentExtensions");
        result.Output.ShouldContain("FriendlyPublishedElementExtensions");
        result.Output.ShouldContain("FriendlyUrlHelperExtensions");
    }

    /// <summary>
    /// Creates a throwaway consumer project next to the packed nupkg that references the package and the
    /// given Umbraco version, then restores and builds it. The NuGet.Config only allows the local folder
    /// and nuget.org so the freshly packed package is the one that gets used.
    /// </summary>
    private static async Task<(int ExitCode, string Output)> RestoreConsumerAsync(
        string packageDirectory, string packageVersion, string umbracoVersion, string targetFramework) {
        var directory = Path.Combine(packageDirectory, $"consumer-{umbracoVersion}");
        Directory.CreateDirectory(directory);

        // Warnings are errors so NuGet dependency warnings (NU1608 etc.) fail the restore, except
        // vulnerability warnings and SUH0001 which we want to see in the output without failing.
        var project = Path.Combine(directory, "Consumer.csproj");
        await File.WriteAllTextAsync(project, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>{targetFramework}</TargetFramework>
                <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
                <WarningsNotAsErrors>NU1901;NU1902;NU1903;NU1904;SUH0001</WarningsNotAsErrors>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Shorthand.UmbracoHelpers" Version="{packageVersion}" />
                <PackageReference Include="Umbraco.Cms.Web.Common" Version="{umbracoVersion}" />
              </ItemGroup>
            </Project>
            """, TestCancellationToken);

        // A single banned extension call so the packaged analyzer has something to report.
        await File.WriteAllTextAsync(
            Path.Combine(directory, "Consumer.cs"),
            """
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Consumer {
                public IFriendlyPublishedContentHelper Helper { get; set; }

                public string Use(IPublishedContent content) => content.Url();
            }
            """,
            TestCancellationToken);

        var config = Path.Combine(directory, "NuGet.Config");
        await File.WriteAllTextAsync(config, $"""
            <configuration>
              <packageSources>
                <clear />
                <add key="local" value="{System.Security.SecurityElement.Escape(packageDirectory)}" />
                <add key="nuget" value="https://api.nuget.org/v3/index.json" />
              </packageSources>
            </configuration>
            """, TestCancellationToken);

        var restore = await RunDotnetAsync(
            "restore", project, "--nologo", "-v:q",
            "--configfile", config);
        if(restore.ExitCode != 0) {
            return restore;
        }

        return await RunDotnetAsync("build", project, "--no-restore", "--nologo", "-v:q");
    }

    /// <summary>
    /// Builds the given fixture project for the current Umbraco variant, with the analyzer opt-out property set as requested.
    /// </summary>
    private static async Task<(int ExitCode, string Output)> BuildAsync(string project, bool disabled) {
        return await RunDotnetAsync(
            "build", project, "--nologo", "-v:q",
            $"-p:UmbracoMajorVersion={_umbracoMajor}",
            $"-p:DisableShorthandUmbracoHelpersBannedSymbols={disabled.ToString().ToLowerInvariant()}");
    }

    /// <summary>
    /// Runs <c>dotnet</c> with the given arguments and returns the exit code together with stdout and stderr combined.
    /// </summary>
    private static async Task<(int ExitCode, string Output)> RunDotnetAsync(params string[] arguments) {
        var startInfo = new ProcessStartInfo("dotnet") {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        foreach(var argument in arguments) {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start dotnet.");

        // Read both streams concurrently so neither pipe buffer fills up and blocks the process.
        var output = process.StandardOutput.ReadToEndAsync(TestCancellationToken);
        var error = process.StandardError.ReadToEndAsync(TestCancellationToken);

        await process.WaitForExitAsync(TestCancellationToken);

        return (process.ExitCode, (await output) + (await error));
    }
}
