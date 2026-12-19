using Godot;
using GodotEnhancedInput;

namespace GodotEnhancedInput.Demo.Brawler;

/// <summary>
/// A grab-and-escape moment from a brawler, with a replay button: F9 starts and stops recording the player's input to a
/// file, F10 plays the file back into the same player. Struggle uses <see cref="WaggleTrigger"/>, Punch's strength
/// goes through <see cref="PeakHoldModifier"/>.
/// </summary>
public partial class Brawler : Node2D
{
    public const string ReplayPath = "user://brawler_replay/last.json";

    public EnhancedInputAction Struggle { get; } = EnhancedInputAction.Create("struggle", ActionValueKind.Axis1D);
    public EnhancedInputAction Punch { get; } = EnhancedInputAction.Create("punch", ActionValueKind.Axis1D);
    public EnhancedInputAction Record { get; } = EnhancedInputAction.Create("record");
    public EnhancedInputAction Replay { get; } = EnhancedInputAction.Create("replay");
    public EnhancedInputMappingContext Grabbed { get; } = EnhancedInputMappingContext.Create("grabbed");
    public EnhancedInputMappingContext Tools { get; } = EnhancedInputMappingContext.Create("replay_tools");

    [IgnoreMember]
    public InputUserNode Player { get; private set; }
    [IgnoreMember]
    public int Escapes { get; private set; }
    [IgnoreMember]
    public float PunchStrength { get; private set; }
    [IgnoreMember]
    public int StruggleFlips { get; private set; }
    [IgnoreMember]
    public Error LastSave { get; private set; } = Error.Unavailable;
    [IgnoreMember]
    public bool ReplayFinished { get; private set; }

    private readonly System.Collections.Generic.List<TriggerProgress> _progress = new();

    public override void _EnterTree()
    {
        Grabbed.Add(Struggle, InputSource.ForKeyAxis1D(Key.D, Key.A), new WaggleTrigger());
        Grabbed.Add(Struggle, InputSource.ForJoyAxis(JoyAxis.LeftX), new WaggleTrigger());
        Grabbed.Add(Punch, InputSource.ForKey(Key.J));
        // An analog trigger: the strength falls slowly after a hard squeeze, so easing off a little keeps it.
        Grabbed.Add(Punch, InputSource.ForJoyAxis(JoyAxis.TriggerRight), new PeakHoldModifier());
        Tools.Add(Record, InputSource.ForKey(Key.F9), new PressedTrigger());
        Tools.Add(Replay, InputSource.ForKey(Key.F10), new PressedTrigger());

        Player = new InputUserNode
        {
            Name = "Player",
            Configuration = new EnhancedInputConfig
            {
                Actions = new() { Struggle, Punch, Record, Replay },
                Contexts = new() { Grabbed, Tools },
                StartupContexts = new() { Grabbed, Tools },
            },
        };
        AddChild(Player);
    }

    public override void _Ready()
    {
        var user = Player.User;
        var scope = user.CreateScope(this);
        scope.OnTriggered(Struggle, () => Escapes++);
        scope.OnTriggered(Record, ToggleRecording);
        scope.OnTriggered(Replay, StartReplay);
        user.Recording.ReplayFinished += () => ReplayFinished = true;
    }

    public override void _PhysicsProcess(double delta)
    {
        var frame = Player.User.Physics;
        PunchStrength = frame.Read<float>(Punch);
        _progress.Clear();
        Player.User.GetTriggerProgress(Struggle, _progress);
        StruggleFlips = _progress.Count > 0 ? _progress[0].Count : 0;
    }

    [IgnoreMember]
    private void ToggleRecording()
    {
        var recording = Player.User.Recording;
        // The F9 press that stopped the recording is in it: when the replay presses it again, leave it alone.
        if (recording.IsReplaying) return;
        if (!recording.IsRecording)
        {
            recording.Start("brawler grab");
            return;
        }
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath("user://brawler_replay"));
        LastSave = recording.Stop().Save(ReplayPath);
    }

    [IgnoreMember]
    private void StartReplay()
    {
        if (!FileAccess.FileExists(ReplayPath)) return;
        Escapes = 0;
        ReplayFinished = false;
        Player.User.Recording.StartReplay(InputRecording.Load(ReplayPath));
    }
}
