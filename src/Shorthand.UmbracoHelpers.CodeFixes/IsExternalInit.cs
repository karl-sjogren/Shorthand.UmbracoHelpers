#pragma warning disable IDE0130 // Polyfill must live in the BCL namespace.
namespace System.Runtime.CompilerServices;
#pragma warning restore IDE0130

// Polyfill so init-only properties compile on netstandard2.0.
internal static class IsExternalInit;
