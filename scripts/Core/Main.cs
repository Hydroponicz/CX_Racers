using CXRacers.Race;
using CXRacers.Tracks;
using CXRacers.UI;
using Godot;

namespace CXRacers.Core;

/// <summary>Root of Main.tscn. Switches between menu, settings, track vote and race.</summary>
public partial class Main : Node
{
    private Node _current;
    private string _lastTrackId = "";

    public override void _Ready() => ShowMainMenu();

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
