# Analyzers

The `Shorthand.UmbracoHelpers` package includes a Roslyn analyzer and code fix that steer code
away from Umbraco's static friendly extension methods and towards the injectable helper
interfaces. They are part of the main package, so you don't need to install anything else.

| Id | Title | Severity |
| -- | ----- | -------- |
| [SUH0001](SUH0001.md) | Use the injectable friendly helper instead of the Umbraco extension method | Warning |

Notes:

- Diagnostic help links point at the `develop` branch.
- The analyzer doesn't depend on the Umbraco version, so it behaves the same with the 17.x, 18.x
  and 19.x packages.
- Calls in generated code, such as compiled Razor views, are not reported.
- Set the MSBuild property `DisableShorthandUmbracoHelpersBannedSymbols` to `true` to turn the
  analyzer off for a project, or change its severity in `.editorconfig`:

  ```ini
  [*.cs]
  dotnet_diagnostic.SUH0001.severity = none
  ```
