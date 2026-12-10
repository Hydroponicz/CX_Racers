using System;
using CXRacers.Race;
using CXRacers.Tracks;
using CXRacers.UI;
using CXRacers.Streaming;
using Godot;

namespace CXRacers.Core;

/// <summary>Root of Main.tscn. Switches between menu, settings, track vote and race.</summary>
public partial class Main : Node
{
    private Node _current;
    private string _lastTrackId = "";

    public override void _Ready()
    {
        // Developer options, passed after "--" on the command line, e.g.
        //   godot -- --screen=settings --screenshot=/tmp/settings.png
        // --screen: menu | settings | vote | race[:track_id]
        // --screenshot: save the window after ~2 seconds and quit.
        // --join=alice,bob: pretend these viewers typed !join (to test viewer karts without a stream).
        string screen = "menu", screenshot = "";
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--screen=")) screen = arg["--screen=".Length..];
            else if (arg.StartsWith("--screenshot=")) screenshot = arg["--screenshot=".Length..];
            else if (arg.StartsWith("--join="))
                foreach (var name in arg["--join=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    StreamHub.Instance.InjectLocal($"{name.Trim()}: !join");
        }

        if (screen == "settings") ShowSettings();
        else if (screen == "vote") ShowMapVote();
        else if (screen.StartsWith("race")) StartRace(TrackLibrary.Get(screen.Contains(':') ? screen[(screen.IndexOf(':') + 1)..] : ""));
        else ShowMainMenu();

        if (screenshot.Length > 0) TakeScreenshotAndQuit(screenshot);
    }

    private async void TakeScreenshotAndQuit(string path)
    {
        await ToSignal(GetTree().CreateTimer(2.0, processAlways: true), SceneTreeTimer.SignalName.Timeout);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var err = GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"Screenshot saved to {path}: {err}");
        GetTree().Quit();
    }

    private void Swap(Node next)
    {
        GetTree().Paused = false;
        if (_current != null) _current.QueueFree();
        _current = next;
        AddChild(next);
    }

    private void ShowMainMenu()
    {
        var menu = new MainMenu();
        menu.PlayPressed += ShowMapVote;
        menu.QuickRacePressed += () => StartRace(TrackLibrary.All[Game.Instance.Rng.Next(TrackLibrary.All.Count)]);
        menu.SettingsPressed += ShowSettings;
        menu.QuitPressed += () => GetTree().Quit();
        Swap(menu);
    }

    private void ShowSettings()
    {
        var settings = new SettingsMenu();
        settings.Closed += ShowMainMenu;
        Swap(settings);
    }

    private void ShowMapVote()
    {
        var vote = new MapVoteScreen();
        vote.Setup(_lastTrackId);
        vote.TrackChosen += StartRace;
        vote.BackPressed += ShowMainMenu;
        Swap(vote);
    }

    private void StartRace(TrackDefinition track)
    {
        _lastTrackId = track.Id;
        var race = new RaceManager { Name = "Race" };
        race.Setup(track);
        race.RaceCompleted += _ => ShowMapVote();
        race.QuitRequested += ShowMainMenu;
        race.RestartRequested += () => StartRace(track);
        Swap(race);
    }
}
