using System.Collections.Generic;
using Godot;

namespace CXRacers.Audio;

/// <summary>
/// Plays sound effects. Each sound is art/audio/sfx/&lt;name&gt;.ogg (or .wav/.mp3) if that file
/// exists, otherwise the built-in synthesized version from <see cref="SfxSynth"/>.
/// All sounds go through the "SFX" bus, whose volume is a setting.
/// </summary>
public static class Sfx
{
    public const string Bus = "SFX";
    private const string ArtFolder = "res://art/audio/sfx/";
    private static readonly Dictionary<string, AudioStream> Cache = new();

    public static void EnsureBus(float volumePercent)
    {
        int idx = AudioServer.GetBusIndex(Bus);
        if (idx < 0)
        {
            AudioServer.AddBus();
            idx = AudioServer.BusCount - 1;
            AudioServer.SetBusName(idx, Bus);
            AudioServer.SetBusSend(idx, "Master");
        }
        SetVolume(volumePercent);
    }

    public static void SetVolume(float percent)
    {
        int idx = AudioServer.GetBusIndex(Bus);
        if (idx < 0) return;
        AudioServer.SetBusMute(idx, percent <= 0);
        AudioServer.SetBusVolumeDb(idx, Mathf.LinearToDb(Mathf.Clamp(percent / 100f, 0.001f, 1f)));
    }

    /// <summary>Drops cached streams (call on shutdown so nothing outlives the engine).</summary>
    public static void ClearCache() => Cache.Clear();

    public static AudioStream Get(string name)
    {
        if (Cache.TryGetValue(name, out var cached)) return cached;
        AudioStream stream = null;
        foreach (var ext in new[] { ".ogg", ".wav", ".mp3" })
        {
            string path = ArtFolder + name + ext;
            if (ResourceLoader.Exists(path)) { stream = GD.Load<AudioStream>(path); break; }
        }
        bool loops = SfxSynth.Sounds.TryGetValue(name, out var l) && l;
        if (stream == null)
            stream = ToWav(SfxSynth.Make(name), loops);
        else if (loops)
            SetLoop(stream);
        Cache[name] = stream;
        return stream;
    }

    /// <summary>A one-shot sound at a point in the world (survives the node that caused it).</summary>
    public static void PlayAt(Node context, string name, Vector3 position, float volumeDb = 0f, float pitch = 1f)
    {
        if (context == null || !context.IsInsideTree()) return;
        var player = new AudioStreamPlayer3D
        {
            Stream = Get(name),
            Bus = Bus,
            VolumeDb = volumeDb,
            PitchScale = pitch * (float)GD.RandRange(0.95, 1.05),
            UnitSize = 12f,
            MaxDistance = 140f,
            AttenuationFilterCutoffHz = 9000f,
        };
        context.GetTree().CurrentScene.AddChild(player);
        player.GlobalPosition = position;
        player.Finished += player.QueueFree;
        player.Play();
    }

    /// <summary>A non-positional sound (UI, the player's own item, countdown).</summary>
    public static void Play(Node context, string name, float volumeDb = 0f, float pitch = 1f)
    {
        if (context == null || !context.IsInsideTree()) return;
        var player = new AudioStreamPlayer { Stream = Get(name), Bus = Bus, VolumeDb = volumeDb, PitchScale = pitch };
        context.GetTree().Root.AddChild(player);
        player.Finished += player.QueueFree;
        player.Play();
    }

    /// <summary>A looping positional sound attached to a node (engine, tyre squeal).</summary>
    public static AudioStreamPlayer3D Loop(Node3D parent, string name, float volumeDb, float maxDistance = 60f)
    {
        var player = new AudioStreamPlayer3D
        {
            Stream = Get(name),
            Bus = Bus,
            VolumeDb = volumeDb,
            UnitSize = 6f,
            MaxDistance = maxDistance,
            Autoplay = true,
        };
        parent.AddChild(player);
        return player;
    }

    private static void SetLoop(AudioStream stream)
    {
        switch (stream)
        {
            case AudioStreamOggVorbis ogg: ogg.Loop = true; break;
            case AudioStreamMP3 mp3: mp3.Loop = true; break;
            case AudioStreamWav wav when wav.LoopMode == AudioStreamWav.LoopModeEnum.Disabled:
                wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
                wav.LoopEnd = (int)(wav.GetLength() * wav.MixRate);
                break;
        }
    }

    private static AudioStreamWav ToWav(float[] samples, bool loop)
    {
        var data = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            short v = (short)Mathf.Clamp(samples[i] * 32767f, -32768f, 32767f);
            data[i * 2] = (byte)(v & 0xff);
            data[i * 2 + 1] = (byte)((v >> 8) & 0xff);
        }
        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = SfxSynth.SampleRate,
            Stereo = false,
            Data = data,
            LoopMode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled,
            LoopBegin = 0,
            LoopEnd = loop ? samples.Length : 0,
        };
    }
}
