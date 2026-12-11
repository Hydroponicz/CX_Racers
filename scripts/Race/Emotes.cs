using System.Collections.Generic;
using Godot;

namespace CXRacers.Race;

/// <summary>
/// The pictures Emote Spam drops: every image in res://art/emotes/ (png, jpg, webp).
/// Add or remove files to change them; with none, the item falls back to text (GG, LOL...).
/// </summary>
public static class Emotes
{
    public const string Folder = "res://art/emotes/";
    private static List<Texture2D> _all;

    public static IReadOnlyList<Texture2D> All => _all ??= Load();

    public static Texture2D Random() =>
        All.Count == 0 ? null : All[Core.Game.Instance.Rng.Next(All.Count)];

    private static List<Texture2D> Load()
    {
        var list = new List<Texture2D>();
        if (!DirAccess.DirExistsAbsolute(Folder)) return list;
        foreach (var file in ResourceLoader.ListDirectory(Folder))
        {
            string ext = file.GetExtension().ToLowerInvariant();
            if (ext is "png" or "jpg" or "jpeg" or "webp" && GD.Load<Texture2D>(Folder + file) is { } tex) list.Add(tex);
        }
        return list;
    }
}
