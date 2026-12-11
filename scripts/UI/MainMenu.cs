using System;
using CXRacers.Core;
using CXRacers.Streaming;
using Godot;

namespace CXRacers.UI;

public partial class MainMenu : Control
{
    public event Action PlayPressed;
    public event Action QuickRacePressed;
    public event Action AutoModePressed;
    public event Action SettingsPressed;
    public event Action RacerPressed;
    public event Action QuitPressed;

    private Label _status;

    public override void _Ready()
    {
        UiKit.FullRect(this);
        Theme = UiKit.Theme;
        AddChild(UiKit.FullRect(new ColorRect { Color = new Color("14161f") }));

        var center = UiKit.FullRect(new CenterContainer());
        AddChild(center);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 16);
        center.AddChild(column);

        column.AddChild(UiKit.Label("CX RACERS", 120, UiKit.Accent, HorizontalAlignment.Center));
        column.AddChild(UiKit.Label("Your chat picks the track. Your chat causes the chaos.", 26, new Color("adb5bd"), HorizontalAlignment.Center));
        column.AddChild(new Control { CustomMinimumSize = new Vector2(0, 30) });

        var play = UiKit.Button("Race (chat votes the track)", () => PlayPressed?.Invoke(), 460);
        column.AddChild(play);
        column.AddChild(UiKit.Button("Quick race (random track)", () => QuickRacePressed?.Invoke(), 460));
        var racer = Roster.RacerRoster.Find(Game.Instance.EnabledRacers, Game.Instance.Settings.PlayerRacer);
        column.AddChild(UiKit.Button($"Your racer: {racer?.Name ?? "My own kart"}  ▸", () => RacerPressed?.Invoke(), 460));
        column.AddChild(UiKit.Button("Auto mode (AFK: chat races on its own)", () => AutoModePressed?.Invoke(), 460));
        column.AddChild(UiKit.Button("Settings & stream connections", () => SettingsPressed?.Invoke(), 460));
        column.AddChild(UiKit.Button("Quit", () => QuitPressed?.Invoke(), 460));
        column.AddChild(new Control { CustomMinimumSize = new Vector2(0, 20) });

        _status = UiKit.Label("", 22, Colors.White, HorizontalAlignment.Center);
        column.AddChild(_status);
        column.AddChild(UiKit.Label("Keyboard: WASD / arrows drive   Shift/Space drift   E item   R respawn   C look back   Esc pause",
            18, new Color("868e96"), HorizontalAlignment.Center));
        column.AddChild(UiKit.Label("Controller: A / RT gas   B / LT brake   RB drift   X / LB item   Y look back   Back respawn   Start pause",
            18, new Color("868e96"), HorizontalAlignment.Center));

        StreamHub.Instance.SourceStateChanged += OnSourceState;
        Game.Instance.ViewerJoined += OnViewerJoined;
        RefreshStatus();
        play.CallDeferred(Control.MethodName.GrabFocus);
    }

    public override void _ExitTree()
    {
        if (StreamHub.Instance != null) StreamHub.Instance.SourceStateChanged -= OnSourceState;
        if (Game.Instance != null) Game.Instance.ViewerJoined -= OnViewerJoined;
    }

    private void OnSourceState(ChatPlatform p, ConnectionState s, string t) => RefreshStatus();
    private void OnViewerJoined(ViewerRacer r) => RefreshStatus();

    private void RefreshStatus()
    {
        string Line(ChatPlatform p)
        {
            var (state, _) = StreamHub.Instance.GetState(p);
            return $"{p}: {state}";
        }
        _status.Text = $"{Line(ChatPlatform.Twitch)}   •   {Line(ChatPlatform.Kick)}   •   {Line(ChatPlatform.YouTube)}" +
                       $"\nViewers queued to race (!join): {Game.Instance.Roster.Count}";
    }
}
