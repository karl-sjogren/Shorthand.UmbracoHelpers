using Microsoft.CodeAnalysis.Testing;
using static Shorthand.UmbracoHelpers.Analyzers.Tests.FriendlyExtensionUsageVerifier;

namespace Shorthand.UmbracoHelpers.Analyzers.Tests;

public class FriendlyExtensionUsageAnalyzerTests {
    [Fact]
    public async Task ReportsAllFriendlyExtensionClassesAsync() {
        const string source = """
            using Microsoft.AspNetCore.Mvc;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                public void Use(IPublishedElement element, IPublishedContent content, IUrlHelper url) {
                    _ = {|SUH0001:element.IsVisible()|};
                    _ = {|SUH0001:content.Url()|};
                    _ = {|SUH0001:url.SurfaceAction("action", "controller")|};
                    _ = {|SUH0001:"/image".GetCropUrl(width: 10)|};
                }
            }
            """;

        await VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task ReportsStaticCallsAndMethodGroupsAsync() {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                public IEnumerable<string> Use(IPublishedContent content, IEnumerable<IPublishedContent> items) {
                    _ = {|SUH0001:FriendlyPublishedContentExtensions.Url(content)|};
                    _ = {|SUH0001:Umbraco.Extensions.FriendlyPublishedContentExtensions.Url(content, null)|};
                    Func<IPublishedElement, bool> visible = {|SUH0001:FriendlyPublishedElementExtensions.IsVisible|};
                    return items.Where(visible).Select(item => item.Key.ToString());
                }
            }
            """;

        await VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task ReportsMessageWithHelperAndMethodAsync() {
        const string source = """
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                public string Use(IPublishedContent content) => {|#0:content.Url()|};
            }
            """;

        var expected = new DiagnosticResult(FriendlyExtensionUsageAnalyzer.Rule)
            .WithLocation(0)
            .WithArguments("IFriendlyPublishedContentHelper", "Url", "FriendlyPublishedContentExtensions");

        await VerifyAnalyzerAsync(source, expected);
    }

    [Fact]
    public async Task IgnoresHelperInterfaceCallsAsync() {
        const string source = """
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;

            public class Probe(IFriendlyPublishedContentHelper helper) {
                public string Use(IPublishedContent content) => helper.Url(content);
            }
            """;

        await VerifyAnalyzerAsync(source);
    }

    [Fact]
    public async Task DisabledPropertyTurnsAnalyzerOffAsync() {
        const string source = """
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                public string Use(IPublishedContent content) => content.Url();
            }
            """;

        await VerifyAnalyzerAsync(source, disabled: true);
    }
}
