using ChatTwo.Code;
using FFXIVClientStructs.FFXIV.Client.UI;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace ChatTwo;

// Each choice is copied when editing settings, so Discard does not change live alerts.
[Serializable]
public sealed class BeaconSoundChoice
{
    // 0 = bundled chime, 1 = native chat sound, 2 = local file, 3 = silent.
    public int Source;
    // -1 preserves the notification-specific default for existing configurations.
    public int BuiltInChime = -1;
    public int GameSound = 1;
    public string FilePath = "";
    public float Volume = .65f;

    public BeaconSoundChoice Clone() => new()
    {
        Source = Math.Clamp(Source, 0, 3), BuiltInChime = Math.Clamp(BuiltInChime, -1, 2),
        GameSound = Math.Clamp(GameSound, 1, 16),
        FilePath = FilePath ?? "", Volume = float.IsFinite(Volume) ? Math.Clamp(Volume, 0, 1) : .65f
    };
    public static BeaconSoundChoice Legacy(string? path) => new()
    {
        Source = string.IsNullOrWhiteSpace(path) ? 0 : 2, FilePath = path ?? "", Volume = 1f
    };
    public int ResolveBuiltIn(int kind) => BuiltInChime is >= 0 and <= 2 ? BuiltInChime : Math.Clamp(kind, 0, 2);
    public static string BuiltInName(int kind) => kind == 0 ? "Dreamy" : kind == 1 ? "Glass" : "Droplet";
    public static string ConversationKey(string name, uint world) => $"{world}:{name.ToUpperInvariant()}";
}

// Keep the supported channel set explicit: no combat, loot or system spam.
[Serializable]
public sealed class BeaconChannelSound
{
    public bool Enabled;
    public BeaconSoundChoice Choice = new();

    public BeaconChannelSound Clone() => new()
    {
        Enabled = Enabled,
        Choice = (Choice ?? new BeaconSoundChoice()).Clone()
    };

    internal static readonly ChatType[] Channels =
    [
        ChatType.CrossParty, ChatType.Alliance, ChatType.FreeCompany,
        ChatType.Say, ChatType.Yell, ChatType.Shout, ChatType.NoviceNetwork,
        ChatType.Linkshell1, ChatType.Linkshell2, ChatType.Linkshell3, ChatType.Linkshell4,
        ChatType.Linkshell5, ChatType.Linkshell6, ChatType.Linkshell7, ChatType.Linkshell8,
        ChatType.CrossLinkshell1, ChatType.CrossLinkshell2, ChatType.CrossLinkshell3, ChatType.CrossLinkshell4,
        ChatType.CrossLinkshell5, ChatType.CrossLinkshell6, ChatType.CrossLinkshell7, ChatType.CrossLinkshell8,
        ChatType.StandardEmote, ChatType.CustomEmote, ChatType.PvpTeam,
        ChatType.ExtraChatLinkshell1, ChatType.ExtraChatLinkshell2, ChatType.ExtraChatLinkshell3, ChatType.ExtraChatLinkshell4,
        ChatType.ExtraChatLinkshell5, ChatType.ExtraChatLinkshell6, ChatType.ExtraChatLinkshell7, ChatType.ExtraChatLinkshell8
    ];

    internal static bool Supports(ChatType type) => Array.IndexOf(Channels, type) >= 0;
}

// Single local playback channel. Native sounds use the game's mixer, not the Windows file player.
// No game chat commands are sent. No remote audio, recording or uploads.
internal sealed class BeaconAudio : IDisposable
{
    private WaveOutEvent? output;
    private IDisposable? reader;
    public string Status { get; private set; } = "Pick a sound and give it a listen.";
    public void Tick()
    {
        if (output is not null && output.PlaybackState == PlaybackState.Stopped)
        {
            Dispose();
            if (Status.StartsWith("Playing ", StringComparison.Ordinal)) Status = "Playback finished.";
        }
    }
    public void Stop()
    {
        Dispose();
        Status = "Audio stopped.";
    }
    public void Dispose()
    {
        var device = output; output = null;
        var file = reader; reader = null;
        try { device?.Dispose(); } catch { }
        try { file?.Dispose(); } catch { }
    }
    public unsafe void Play(BeaconSoundChoice choice, int kind)
    {
        Dispose();
        try
        {
            if (choice.Source == 3) { Status = "Silent. Peace and quiet."; return; }
            if (choice.Source == 1)
            {
                if (!Plugin.ClientState.IsLoggedIn || Plugin.ClientState.IsPvP)
                { Status = "Game sounds can be tested while logged in outside PvP."; return; }
                int sound = Math.Clamp(choice.GameSound, 1, 16);
                UIGlobals.PlaySoundEffect((uint)(sound + 36));
                Status = $"Requested game sound {sound}. Uses your game audio volume.";
                return;
            }
            float volume = float.IsFinite(choice.Volume) ? Math.Clamp(choice.Volume, 0f, 1f) : .65f;
            if (volume == 0f) { Status = "Volume is 0%. Increase it to hear the sound."; return; }
            IWaveProvider provider;
            string displayName;
            if (choice.Source == 0)
            {
                int chime = choice.ResolveBuiltIn(kind);
                string fileName = chime == 0 ? "target.wav" : chime == 1 ? "mention.wav" : "arrival.wav";
                // Dalamud can load a DLL from memory, so Assembly.Location is not reliable.
                var stream = typeof(Plugin).Assembly.GetManifestResourceStream("ChatBeacon.Sounds." + fileName);
                if (stream is null) { Status = "Built-in chime resource missing. Rebuild ChatBeacon."; return; }
                WaveFileReader wave;
                try { wave = new WaveFileReader(stream); }
                catch { stream.Dispose(); throw; }
                // WaveFileReader does not own caller-provided streams. Dispose both.
                reader = new ChimeResources(wave, stream);
                var samples = wave.ToSampleProvider();
                if (samples.WaveFormat.SampleRate != 44100)
                    samples = new WdlResamplingSampleProvider(samples, 44100);
                if (samples.WaveFormat.Channels == 1)
                    samples = new MonoToStereoSampleProvider(samples);
                provider = new VolumeSampleProvider(samples) { Volume = volume }.ToWaveProvider16();
                displayName = BeaconSoundChoice.BuiltInName(chime) + " (built-in chime)";
            }
            else
            {
                string path = (choice.FilePath ?? "").Trim().Trim('"');
                var ext = Path.GetExtension(path);
                if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) ||
                    !(ext.Equals(".wav", StringComparison.OrdinalIgnoreCase) || ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase)) || !File.Exists(path))
                { Status = "Choose an existing local WAV or MP3 file."; return; }
                if (new FileInfo(path).Length > 20 * 1024 * 1024)
                { Status = "Choose a sound under 20 MB."; return; }
                var file = new AudioFileReader(path);
                reader = file;
                if (file.TotalTime > TimeSpan.FromSeconds(30))
                { Dispose(); Status = "Choose a clip no longer than 30 seconds."; return; }
                file.Volume = volume;
                provider = file;
                displayName = Path.GetFileName(path);
            }
            output = new WaveOutEvent { DesiredLatency = 100, NumberOfBuffers = 2 };
            output.Init(provider);
            output.Play();
            Status = "Playing " + displayName + ".";
        }
        catch (Exception ex)
        {
            Dispose();
            Status = $"Playback failed ({ex.GetType().Name}): {ex.Message}";
            Plugin.Log.Warning(ex, "ChatBeacon notification playback failed");
        }
    }

    private sealed class ChimeResources(WaveFileReader wave, Stream stream) : IDisposable
    {
        public void Dispose()
        {
            try { wave.Dispose(); }
            finally { stream.Dispose(); }
        }
    }
}
