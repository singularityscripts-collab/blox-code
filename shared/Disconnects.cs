namespace BloxCode.Core;

/// <summary>What a Roblox disconnect code means, in plain words.</summary>
/// <param name="CanReturn">Going back to the same server makes sense: it was the connection, not the game or the server.</param>
public sealed record DropReason(string Title, string Body, bool CanReturn);

/// <summary>
/// The codes Roblox gives a lost connection (its ConnectionError list). Only the ones a player meets
/// are explained; the others say their number, which is what to search for.
/// </summary>
public static class Disconnects
{
    /// <summary>The server or the way to it went silent.</summary>
    public const int ConnectionLost = 277;

    /// <summary>Leaving on purpose, or going from one place of a game to another.</summary>
    public static bool IsNormal(int code) => code is 0 or 276 or 285 or 293 or 301 or 302 or 308 or 522 or 775;

    public static DropReason Explain(int code) => code switch
    {
        266 or 277 or 279 or 290 or 296 or 297 or 298 or (>= 1024 and < 1100) =>
            new(L.T("The connection dropped"), L.F($"Your internet or the way to the server failed (error {code})."), true),
        278 => new(L.T("You were idle for too long"), L.F($"Roblox disconnects after about 20 minutes without playing (error {code})."), true),
        264 => new(L.T("Your account joined from another place"), L.F($"The same account can only be in one game at a time (error {code}). If it wasn't you, change your password."), false),
        267 or 291 => new(L.T("The game removed you"), L.F($"It was the game that did it, not your internet (error {code})."), false),
        273 or 286 => new(L.T("You were taken out of this server"), L.F($"Another device joined with your account, or the server's owner removed you (error {code})."), false),
        271 or 288 => new(L.T("The server closed"), L.F($"It was shut down, often for an update of the game (error {code}). Joining again takes you to another one."), false),
        289 => new(L.T("The server closed"), L.F($"It ran out of memory (error {code}). It isn't your PC."), false),
        274 or 275 => new(L.T("The game is under maintenance"), L.F($"Its servers were closed for that (error {code}). Try again later."), false),
        280 => new(L.T("Roblox is out of date"), L.F($"The server wants a newer Roblox (error {code}). Open it again to update."), false),
        287 or 309 => new(L.T("Roblox closed this game"), L.F($"It is under review by Roblox (error {code})."), false),
        307 => new(L.T("Your screen time is over"), L.F($"It is the limit set in your parental controls (error {code})."), false),
        _ => new(L.T("You were disconnected"), L.F($"Roblox gave error {code}."), false),
    };
}
