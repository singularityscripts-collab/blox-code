using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;

namespace BloxCode.Core;

/// <summary>A downloaded package isn't the one Roblox published: cut short or changed on the way.</summary>
public sealed class DamagedDownloadException(string message) : Exception(message);

/// <summary>Roblox runs from the very folder that has to be replaced.</summary>
public sealed class RobloxOpenException(string app) : IOException(L.F($"{app} is still open from this version. Close it and try again."));

/// <summary>This launch was to open beside another window, and could only take its place: it would close someone's game.</summary>
public sealed class NoRoomBesideException() : IOException(L.T("Another Roblox window couldn't be opened beside the one that is open."));

/// <summary>
/// Why a launch failed, for the person looking at the window: what happened and what to do about it.
/// The technical text goes to the log.
/// </summary>
public sealed record LaunchProblem(string What, string Fix)
{
    private const int DiskFull = unchecked((int)0x80070070), HandleDiskFull = unchecked((int)0x80070027);
    private const int SharingViolation = unchecked((int)0x80070020), LockViolation = unchecked((int)0x80070021);

    public static LaunchProblem From(Exception error, long? diskFree = null)
    {
        var chain = Chain(error).ToList();
        T? Find<T>(Func<T, bool>? where = null) where T : Exception => chain.OfType<T>().FirstOrDefault(e => where is null || where(e));

        if (Find<PinnedVersionGoneException>() is not null)
            return new(L.T("Roblox no longer offers the version you pinned."),
                L.T("Open Settings, clear the box under Roblox version, and launch again to get the latest one."));

        if (Find<InvalidChannelException>() is not null)
            return new(L.T("Roblox doesn't recognise the channel set in Blox Code."),
                L.F($"Open Settings and set Roblox channel back to {Settings.DefaultChannel}."));

        if (Find<IOException>(e => e.HResult is DiskFull or HandleDiskFull) is not null)
            return new(L.T("The disk is full."),
                (diskFree is { } free ? L.F($"There are {free / 1048576.0:0} MB left. ") : "") + L.T("Roblox needs about 1 GB to install. Free some space and try again."));

        if (Find<RobloxOpenException>() is { } open)
            return new(open.Message, L.T("It may be hidden next to the clock: right-click its icon there and choose Quit."));

        if (Find<NoRoomBesideException>() is { } beside)
            return new(beside.Message, L.T("The game that is open stays as it is. Close it to open this one, or restart the PC and try again."));

        if (Find<IOException>(e => e.HResult is SharingViolation or LockViolation) is not null)
            return new(L.T("Another program is using one of Roblox's files."),
                L.T("Close Roblox, also next to the clock, and try again. If it keeps happening, restart the PC."));

        // SocketException is a Win32Exception too, but its codes mean something else.
        if (Find<Win32Exception>(e => e is not SocketException) is { } start)
            return start.NativeErrorCode switch
            {
                225 or 226 => new(L.T("Your antivirus stopped Roblox from opening."),
                    L.T("Look at its history for Roblox or Blox Code, and allow it if you trust it.")),
                5 => new(L.T("Windows didn't let Roblox open."),
                    L.T("An antivirus usually does this. Look at its history for Roblox or Blox Code.")),
                2 or 3 or 193 or 216 => new(L.T("Roblox's files are missing or damaged."),
                    L.T("On Home, choose Reinstall Roblox, then launch again.")),
                8 or 14 or 1455 => new(L.T("The PC ran out of memory."),
                    L.T("Close some programs, browser tabs included, and try again.")),
                _ => new(L.T("Windows couldn't open Roblox."), L.F($"Windows said: {start.Message}")),
            };

        if (Find<UnauthorizedAccessException>() is not null)
            return new(L.T("Windows didn't let Blox Code change a file it needs."),
                L.T("An antivirus or Windows' ransomware protection usually does this. Allow Blox Code there and try again."));

        if (Find<DamagedDownloadException>() is not null)
            return new(L.T("Part of Roblox arrived damaged, several times in a row."),
                L.T("Usually it's an unstable connection, or an antivirus or VPN changing the download. Turn the VPN off and try again."));

        if (Find<HttpRequestException>(e => e.StatusCode is not null)?.StatusCode is { } status)
            return status switch
            {
                HttpStatusCode.TooManyRequests => new(L.T("Roblox asked us to slow down."), L.T("Wait a few minutes and try again.")),
                >= HttpStatusCode.InternalServerError => new(L.T("Roblox's servers are having trouble."), L.T("There's nothing to fix on your side. Try again in a few minutes.")),
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.ProxyAuthenticationRequired => new(L.T("The network refused the download from Roblox."),
                    L.T("A school or work network, a VPN or a filter may be blocking Roblox. Try another network.")),
                _ => new(L.F($"Roblox's servers gave an answer Blox Code didn't expect ({(int)status})."), L.T("Try again in a few minutes.")),
            };

        if (Find<AuthenticationException>() is not null)
            return new(L.T("Blox Code couldn't make a safe connection to Roblox."),
                L.T("Check that the PC's date and time are right. An antivirus or a school network that inspects traffic can also cause it."));

        if (Find<SocketException>(e => e.SocketErrorCode is SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData
                or SocketError.NetworkUnreachable or SocketError.NetworkDown or SocketError.HostUnreachable) is not null)
            return new(L.T("This PC doesn't seem to be on the internet."),
                L.T("See if a website opens. If it does, turn off the VPN and restart the router."));

        if (Find<TimeoutException>() is not null || Find<OperationCanceledException>() is not null)
            return new(L.T("Roblox's servers took too long to answer."),
                L.T("The connection may be slow or unstable. Try again; if you use a VPN, try without it."));

        if (Find<HttpRequestException>() is not null || Find<SocketException>() is not null)
            return new(L.T("Blox Code couldn't connect to Roblox."),
                L.T("Check your internet. A firewall, a VPN or a school network can also block Roblox."));

        if (Find<InvalidDataException>() is not null || Find<System.Text.Json.JsonException>() is not null)
            return new(L.T("Roblox's servers gave an answer Blox Code didn't understand."),
                L.T("Try again in a few minutes. If it keeps happening, see if there's a newer Blox Code."));

        return new(error is AggregateException ? chain[^1].Message : error.Message,
            L.T("Try again. If it keeps happening, save a report and send it with your question."));
    }

    private static IEnumerable<Exception> Chain(Exception error)
    {
        yield return error;
        var inner = error is AggregateException many ? many.InnerExceptions : error.InnerException is { } one ? new[] { one } : Enumerable.Empty<Exception>();
        foreach (var next in inner.SelectMany(Chain))
            yield return next;
    }
}
