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
        // --say=5:alice: boost   fake chat line after 5 seconds (repeatable).
        // --screenshot-delay=6   seconds before the screenshot (default 2).
        // --screenshot-count=8 --screenshot-interval=1.5   several shots: name_0.png, name_1.png …
        // --autopilot            the AI drives your kart (for testing).
        // --racer=<id>           drive that roster racer (to check a model).
        // --auto                 auto mode (AFK): no human driver, director camera, races loop.
        // --give=HypeRocket      give your kart this item at GO (see ItemKind).
        // --laps=1               race length for this run (not saved).
        // --check-tracks         check every built-in layout (overlaps, tight corners, hazard room) and quit.
        string screen = "menu", screenshot = "";
        double screenshotDelay = 2, screenshotInterval = 1;
        int screenshotCount = 1;
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--screen=")) screen = arg["--screen=".Length..];
            else if (arg.StartsWith("--screenshot=")) screenshot = arg["--screenshot=".Length..];
            else if (arg.StartsWith("--screenshot-delay=")) screenshotDelay = double.Parse(arg["--screenshot-delay=".Length..], System.Globalization.CultureInfo.InvariantCulture);
            else if (arg.StartsWith("--screenshot-count=")) screenshotCount = int.Parse(arg["--screenshot-count=".Length..]);
            else if (arg.StartsWith("--screenshot-interval=")) screenshotInterval = double.Parse(arg["--screenshot-interval=".Length..], System.Globalization.CultureInfo.InvariantCulture);
            else if (arg.StartsWith("--say=") && arg.IndexOf(':') is int colon and > 6)
            {
                double at = double.Parse(arg[6..colon], System.Globalization.CultureInfo.InvariantCulture);
                string line = arg[(colon + 1)..];
                GetTree().CreateTimer(at, processAlways: true).Timeout += () => StreamHub.Instance.InjectLocal(line);
            }
            else if (arg == "--check-tracks")
            {
                bool ok = TrackCheck.Run(out string report);
                GD.Print(report);
                GetTree().Quit(ok ? 0 : 1);
                return;
            }
            else if (arg == "--autopilot") RaceManager.DevAutopilot = true;
            else if (arg.StartsWith("--hazard-cam=")) RaceManager.DevHazardCam = int.Parse(arg["--hazard-cam=".Length..]);
            else if (arg == "--auto") Game.Instance.AutoMode = true;
            else if (arg.StartsWith("--racer=")) Game.Instance.Settings.PlayerRacer = arg[8..];
            else if (arg.StartsWith("--laps=")) Game.Instance.Settings.Laps = int.Parse(arg[7..]);
            else if (arg.StartsWith("--give=") && Enum.TryParse<Race.Items.ItemKind>(arg[7..], true, out var item)) RaceManager.DevGiveItem = item;
            else if (arg.StartsWith("--join="))
                foreach (var name in arg["--join=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    StreamHub.Instance.InjectLocal($"{name.Trim()}: !join");
        }

        if (screen == "settings") ShowSettings();
        else if (screen == "racers") ShowRacerSelect();
        else if (screen == "vote") ShowMapVote();
        else if (screen.StartsWith("race")) StartRace(TrackLibrary.Get(screen.Contains(':') ? screen[(screen.IndexOf(':') + 1)..] : ""));
        else if (Game.Instance.AutoMode) StartAutoMode();
        else ShowMainMenu();

        if (screenshot.Length > 0) TakeScreenshotsAndQuit(screenshot, screenshotDelay, screenshotCount, screenshotInterval);
    }

    private async void TakeScreenshotsAndQuit(string path, double delay, int count, double interval)
    {
        for (int i = 0; i < count; i++)
        {
            await ToSignal(GetTree().CreateTimer(i == 0 ? delay : interval, processAlways: true), SceneTreeTimer.SignalName.Timeout);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            string file = count == 1 ? path : path.Replace(".png", $"_{i}.png");
            var err = GetViewport().GetTexture().GetImage().SavePng(file);
            GD.Print($"Screenshot saved to {file}: {err}");
        }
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
        Game.Instance.AutoMode = false; // the streamer is back
        var menu = new MainMenu();
        menu.AutoModePressed += StartAutoMode;
        menu.PlayPressed += ShowMapVote;
        menu.QuickRacePressed += () => StartRace(TrackLibrary.All[Game.Instance.Rng.Next(TrackLibrary.All.Count)]);
        menu.SettingsPressed += ShowSettings;
        menu.RacerPressed += ShowRacerSelect;
        menu.QuitPressed += () => GetTree().Quit();
        Swap(menu);
    }

    /// <summary>Races loop on their own: track vote → race → results → vote, with no human driver.</summary>
    private void StartAutoMode()
    {
        Game.Instance.AutoMode = true;
        StreamHub.Instance.Announce("🤖 Auto mode is on: races run by themselves and the camera follows the action. Type !join to drive a kart!");
        ShowMapVote();
    }

    private void ShowRacerSelect()
    {
        var select = new RacerSelect();
        select.Closed += ShowMainMenu;
        Swap(select);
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
