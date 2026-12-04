using ScriptRunner.Core;

namespace ScriptRunner.App.Services;

/// <summary>Speaks text for runner_io.say(). Calls are queued and spoken in order.</summary>
public interface ISpeechService
{
    void Speak(string text);

    void StopSpeaking();

    /// <summary>True while speaking or with speech waiting; listening pauses then, so the app does not hear itself.</summary>
    bool IsSpeaking { get; }
}

/// <summary>Plays a sound file for runner_io.play().</summary>
public interface IAudioService
{
    /// <param name="fileName">The file's name, which gives its type (.wav, .mp3, .ogg).</param>
    Task PlayAsync(string fileName, byte[] data);
}

/// <summary>
/// Keeps passwords in the operating system's secure store (Windows Credential Manager, macOS Keychain,
/// Android Keystore). Secrets are never written to the settings file.
/// </summary>
public interface ISecretStore
{
    /// <summary>False where no secure store is available; the app then never offers to remember a secret.</summary>
    bool IsAvailable { get; }

    string? Load(string key);

    /// <returns>False if the secret could not be saved.</returns>
    bool Save(string key, string secret);

    void Delete(string key);
}

/// <summary>
/// What each platform's app (desktop or Android) provides to the shared user interface. <paramref name="Listener"/>
/// is null where the app cannot listen, and <paramref name="Feather"/> where it cannot connect to a Feather by USB
/// (Android). <paramref name="HasKeyboard"/> is true where typing goes straight into the output (a console);
/// otherwise there is an input box.
/// </summary>
public sealed record PlatformServices(ISpeechService Speech, IAudioService Audio, ISecretStore Secrets, string SettingsFolder,
                                      ISpeechListener? Listener = null, IFeatherFinder? Feather = null, bool HasKeyboard = false);

/// <summary>Used where a platform has no implementation: does nothing.</summary>
public sealed class NoSpeech : ISpeechService
{
    public void Speak(string text) { }

    public void StopSpeaking() { }

    public bool IsSpeaking => false;
}

/// <summary>Used where a platform has no secure store: remembers nothing.</summary>
public sealed class NoSecretStore : ISecretStore
{
    public bool IsAvailable => false;

    public string? Load(string key) => null;

    public bool Save(string key, string secret) => false;

    public void Delete(string key) { }
}
