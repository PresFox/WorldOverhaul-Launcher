using System.Text.Json;

namespace WorldOverhaul.Injector;

internal sealed class SteamOperationException(string message, Exception? inner = null, bool requiresSteamLogin = false) : IOException(message, inner)
{
    internal bool RequiresSteamLogin { get; } = requiresSteamLogin;
}

internal sealed record SteamFailure(string Message, bool RequiresSteamLogin = false)
{
    internal const string StartSteam = "Please make sure Steam is running and logged in";
    internal const string QueueFailed = "Steam could not start the Workshop download. Start Steam, sign in and check its connection, then click Check and repair installation.";
    internal const string Generic = "Steam preparation failed. See Diagnostics for details, then click Check and repair installation.";

    internal static SteamFailure FromException(Exception error) => new(
        error.Message.Length is > 0 and <= 300 && !error.Message.Any(char.IsControl) ? error.Message : Generic,
        error is SteamOperationException { RequiresSteamLogin: true });

    // The helper reports a separate user message; stderr remains diagnostic evidence.
    internal static IOException FromProcess(int exitCode, string? report, string stderr)
    {
        string message = Generic;
        bool requiresSteamLogin = false;
        try
        {
            if (report is { Length: <= 2048 } && JsonSerializer.Deserialize<SteamFailure>(report) is { Message: { } text } failure
                && text.Length is > 0 and <= 300 && !text.Any(char.IsControl))
            { message = text; requiresSteamLogin = failure.RequiresSteamLogin; }
        }
        catch (JsonException) { }
        return new SteamOperationException(requiresSteamLogin ? StartSteam : message,
            new IOException($"Steam helper exited with code {exitCode}.\n{stderr}"),requiresSteamLogin);
    }
}
