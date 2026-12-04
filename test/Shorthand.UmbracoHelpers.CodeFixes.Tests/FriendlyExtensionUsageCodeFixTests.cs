using static Shorthand.UmbracoHelpers.CodeFixes.Tests.FriendlyExtensionUsageVerifier;

namespace Shorthand.UmbracoHelpers.CodeFixes.Tests;

public class FriendlyExtensionUsageCodeFixTests {
    [Fact]
    public async Task UsesExistingFieldAsync() {
        const string source = """
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                private readonly IFriendlyPublishedContentHelper _helper;

                public Probe(IFriendlyPublishedContentHelper helper) {
                    _helper = helper;
                }

                public string Use(IPublishedContent content) => {|SUH0001:content.Url(mode: Umbraco.Cms.Core.Models.PublishedContent.UrlMode.Absolute)|};
            }
            """;

        const string fixedSource = """
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                private readonly IFriendlyPublishedContentHelper _helper;

                public Probe(IFriendlyPublishedContentHelper helper) {
                    _helper = helper;
                }

                public string Use(IPublishedContent content) => _helper.Url(content, mode: Umbraco.Cms.Core.Models.PublishedContent.UrlMode.Absolute);
            }
            """;

        await VerifyCodeFixAsync(source, fixedSource);
    }

    [Fact]
    public async Task AddsNewInstancesGroupedWithPreviousAsync() {
        const string source = """
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                private readonly IFriendlyPublishedContentHelper _helper;
                private readonly string _someString;

                public Probe(IFriendlyPublishedContentHelper helper, string someString) {
                    _helper = helper;
                    _someString = someString;
                }

                public bool Use(IPublishedElement element) => {|SUH0001:element.IsVisible()|};
            }
            """;

        const string fixedSource = """
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                private readonly IFriendlyPublishedContentHelper _helper;
                private readonly IFriendlyPublishedElementHelper _friendlyPublishedElementHelper;
                private readonly string _someString;

                public Probe(IFriendlyPublishedContentHelper helper, IFriendlyPublishedElementHelper friendlyPublishedElementHelper, string someString) {
                    _helper = helper;
                    _friendlyPublishedElementHelper = friendlyPublishedElementHelper;
                    _someString = someString;
                }

                public bool Use(IPublishedElement element) => _friendlyPublishedElementHelper.IsVisible(element);
            }
            """;

        await VerifyCodeFixAsync(source, fixedSource);
    }

    [Fact]
    public async Task UsesExistingPropertyAndPrimaryConstructorParameterAsync() {
        const string source = """
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe(IFriendlyPublishedElementHelper elements) {
                protected IFriendlyPublishedContentHelper ContentHelper { get; } = null!;

                public bool Use(IPublishedContent content) => {|SUH0001:content.Value<string>("title")|} != null && {|SUH0001:content.IsVisible()|};
            }
            """;

        const string fixedSource = """
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe(IFriendlyPublishedElementHelper elements) {
                protected IFriendlyPublishedContentHelper ContentHelper { get; } = null!;

                public bool Use(IPublishedContent content) => ContentHelper.Value<string>(content, "title") != null && elements.IsVisible(content);
            }
            """;

        await VerifyCodeFixAsync(source, fixedSource);
    }

    [Fact]
    public async Task AddsPrimaryConstructorParameterAsync() {
        const string source = """
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe(string name) {
                public string Name { get; } = name;

                public string Use(IPublishedContent content) => {|SUH0001:content.Url()|};
            }
            """;

        const string fixedSource = """
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe(string name, IFriendlyPublishedContentHelper friendlyPublishedContentHelper) {
                public string Name { get; } = name;

                public string Use(IPublishedContent content) => friendlyPublishedContentHelper.Url(content);
            }
            """;

        await VerifyCodeFixAsync(source, fixedSource);
    }

    [Fact]
    public async Task AddsParameterAndFieldToExistingConstructorAndAssignsFieldInCorrectOrderAsync() {
        const string source = """
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                private readonly string _name;

                public Probe(string name) {
                    _name = name;
                }

                public string Use(IPublishedContent content) {
                    return _name + {|SUH0001:content.Url()|};
                }
            }
            """;

        const string fixedSource = """
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                private readonly string _name;
                private readonly IFriendlyPublishedContentHelper _friendlyPublishedContentHelper;

                public Probe(string name, IFriendlyPublishedContentHelper friendlyPublishedContentHelper) {
                    _name = name;
                    _friendlyPublishedContentHelper = friendlyPublishedContentHelper;
                }

                public string Use(IPublishedContent content) {
                    return _name + _friendlyPublishedContentHelper.Url(content);
                }
            }
            """;

        await VerifyCodeFixAsync(source, fixedSource);
    }

    [Fact]
    public async Task AddsParameterAndFieldToExistingConstructorButNeverAfterILoggerAsync() {
        const string source = """
            using Microsoft.Extensions.Logging;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                private readonly string _name;
                private readonly ILogger<Probe> _logger;

                public Probe(string name, ILogger<Probe> logger) {
                    _name = name;
                    _logger = logger;
                }

                public string Use(IPublishedContent content) {
                    return _name + {|SUH0001:content.Url()|};
                }
            }
            """;

        const string fixedSource = """
            using Microsoft.Extensions.Logging;
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                private readonly string _name;
                private readonly IFriendlyPublishedContentHelper _friendlyPublishedContentHelper;
                private readonly ILogger<Probe> _logger;

                public Probe(string name, IFriendlyPublishedContentHelper friendlyPublishedContentHelper, ILogger<Probe> logger) {
                    _name = name;
                    _friendlyPublishedContentHelper = friendlyPublishedContentHelper;
                    _logger = logger;
                }

                public string Use(IPublishedContent content) {
                    return _name + _friendlyPublishedContentHelper.Url(content);
                }
            }
            """;

        await VerifyCodeFixAsync(source, fixedSource);
    }

    [Fact]
    public async Task AddsParameterBeforeOptionalParametersAsync() {
        const string source = """
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe(string name, int count = 0) {
                public string Use(IPublishedContent content) => name + count + {|SUH0001:content.Url()|};
            }
            """;

        const string fixedSource = """
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe(string name, IFriendlyPublishedContentHelper friendlyPublishedContentHelper, int count = 0) {
                public string Use(IPublishedContent content) => name + count + friendlyPublishedContentHelper.Url(content);
            }
            """;

        await VerifyCodeFixAsync(source, fixedSource);
    }

    [Fact]
    public async Task AddsConstructorWhenNoneExistsAsync() {
        const string source = """
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                public string Use(IPublishedContent content) => {|SUH0001:content.Url()|};
            }
            """;

        const string fixedSource = """
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                private readonly IFriendlyPublishedContentHelper _friendlyPublishedContentHelper;

                public Probe(IFriendlyPublishedContentHelper friendlyPublishedContentHelper) {
                    _friendlyPublishedContentHelper = friendlyPublishedContentHelper;
                }

                public string Use(IPublishedContent content) => _friendlyPublishedContentHelper.Url(content);
            }
            """;

        await VerifyCodeFixAsync(source, fixedSource);
    }

    [Fact]
    public async Task RewritesStaticCallsAsync() {
        const string source = """
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe(IFriendlyPublishedContentHelper helper) {
                public string Use(IPublishedContent content) => {|SUH0001:FriendlyPublishedContentExtensions.Url(content, culture: "sv")|};
            }
            """;

        const string fixedSource = """
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe(IFriendlyPublishedContentHelper helper) {
                public string Use(IPublishedContent content) => helper.Url(content, culture: "sv");
            }
            """;

        await VerifyCodeFixAsync(source, fixedSource);
    }

    [Fact]
    public async Task AvoidsNameCollisionsAsync() {
        const string source = """
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                private readonly string _friendlyPublishedContentHelper = "";

                public string Use(IPublishedContent content) => _friendlyPublishedContentHelper + {|SUH0001:content.Url()|};
            }
            """;

        const string fixedSource = """
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                private readonly string _friendlyPublishedContentHelper = "";
                private readonly IFriendlyPublishedContentHelper _friendlyPublishedContentHelper1;

                public Probe(IFriendlyPublishedContentHelper friendlyPublishedContentHelper) {
                    _friendlyPublishedContentHelper1 = friendlyPublishedContentHelper;
                }

                public string Use(IPublishedContent content) => _friendlyPublishedContentHelper + _friendlyPublishedContentHelper1.Url(content);
            }
            """;

        await VerifyCodeFixAsync(source, fixedSource);
    }

    [Fact]
    public async Task FixAllInjectsEachHelperOnceAsync() {
        const string source = """
            using Microsoft.AspNetCore.Mvc;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe(string name) {
                public string Use(IPublishedContent content, IUrlHelper url) {
                    return name + {|SUH0001:content.Url()|} + {|SUH0001:{|SUH0001:content.Parent()|}!.Url()|} + {|SUH0001:url.SurfaceAction("a", "c")|};
                }
            }
            """;

        const string fixedSource = """
            using Microsoft.AspNetCore.Mvc;
            using Shorthand.UmbracoHelpers;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe(string name, IFriendlyPublishedContentHelper friendlyPublishedContentHelper, IFriendlyUrlHelper friendlyUrlHelper) {
                public string Use(IPublishedContent content, IUrlHelper url) {
                    return name + friendlyPublishedContentHelper.Url(content) + friendlyPublishedContentHelper.Url(friendlyPublishedContentHelper.Parent(content)!) + friendlyUrlHelper.SurfaceAction(url, "a", "c");
                }
            }
            """;

        await VerifyCodeFixAsync(source, fixedSource, iterations: 1);
    }

    [Fact]
    public async Task OffersNoFixInStaticContextAsync() {
        const string source = """
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                public static string Use(IPublishedContent content) => {|SUH0001:content.Url()|};
            }
            """;

        await VerifyNoCodeFixAsync(source);
    }

    [Fact]
    public async Task OffersNoFixForConditionalAccessAsync() {
        const string source = """
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                public string Use(IPublishedContent content) => content?{|SUH0001:.Url()|};
            }
            """;

        await VerifyNoCodeFixAsync(source);
    }

    [Fact]
    public async Task OffersNoFixWithMultipleConstructorsAsync() {
        const string source = """
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                public Probe() {
                }

                public Probe(string name) {
                }

                public string Use(IPublishedContent content) => {|SUH0001:content.Url()|};
            }
            """;

        await VerifyNoCodeFixAsync(source);
    }

    [Fact]
    public async Task OffersNoFixInFieldInitializerWithoutPrimaryConstructorAsync() {
        const string source = """
            using System;
            using Umbraco.Cms.Core.Models.PublishedContent;
            using Umbraco.Extensions;

            public class Probe {
                private readonly Func<IPublishedContent, string> _url = content => {|SUH0001:content.Url()|};
            }
            """;

        await VerifyNoCodeFixAsync(source);
    }
}
