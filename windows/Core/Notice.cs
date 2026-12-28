namespace BloxCode.Core;

/// <summary>A small card in the corner of the screen while Roblox is open.</summary>
/// <param name="Button">What its button says; null for a card without one.</param>
/// <param name="Copy">The button puts this on the clipboard.</param>
/// <param name="Run">The button does this instead, on the interface's thread, and the card goes away.</param>
/// <param name="Sound">Plays Windows' notification sound.</param>
/// <param name="Stay">How long it stays; null for the usual time.</param>
public sealed record Notice(string Title, string Body, string? Button = null, string? Copy = null, Action? Run = null, bool Sound = false, TimeSpan? Stay = null);
