namespace Yua.Core;

/// <summary>A user-fixable problem with a translation (bad marker, unmappable character...).</summary>
public sealed class TranslationException(string message) : Exception(message);
