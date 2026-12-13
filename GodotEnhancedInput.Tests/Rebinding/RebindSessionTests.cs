using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Rebinding;

/// <summary>
/// #46: rebinding sessions. Changes made through the immediate API while a session is open apply at once and can be
/// undone one by one, kept with Commit or put back with Cancel, also when the settings screen closes.
/// </summary>
[Collection("Godot")]
public sealed class RebindSessionTests
{
    private sealed class Setup : IDisposable
    {
        public readonly UserRig Rig = new();
        public readonly EnhancedInputAction Move = Make.Action("session_move", ActionValueKind.Axis2D);
        public readonly EnhancedInputAction Jump = Make.Action("session_jump");
        public readonly EnhancedInputAction Fire = Make.Action("session_fire");

        public Setup()
        {
            var context = Make.Context("session_gameplay");
            context.Add(Move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D)).Rebindable("move_keys");
            context.Add(Jump, InputSource.ForKey(Key.Space)).Rebindable("jump_key");
            context.Add(Fire, InputSource.ForKey(Key.F)).Rebindable("fire_key");
            Rig.Add(context).Tick();
        }

        public InputUser User => Rig.User;
        public InputUserRebinding Rebinding => User.Rebinding;
        public Key KeyOf(string id) => Rebinding.GetSlot(id).CurrentSource?.Key ?? Key.None;

        public void Dispose() => Rig.Dispose();
    }

    [Fact]
    public void BeginCapture_ForAPartOfASlotWithNoSource_IsNull()
    {
        using var s = new Setup();
        var empty = Make.Context("session_empty");
        empty.Add(Make.Action("session_empty_action"), (InputSource)null).Rebindable("empty_slot");
        s.Rebinding.RegisterContext(empty);
        s.Rebinding.GetSlot("empty_slot").Should().NotBeNull();
        s.Rebinding.BeginCapture("empty_slot", part: 0).Should().BeNull("a slot without a source has no parts");
        s.Rebinding.IsCapturing.Should().BeFalse();
        s.Rebinding.BeginCapture("empty_slot").Should().NotBeNull("the whole slot can still be captured");
    }

    [Fact]
    public void ChangesApplyAtOnce_AndCancel_PutsBackWhatWasThere()
    {
        using var s = new Setup();
        s.Rebinding.Rebind("fire_key", InputSource.ForKey(Key.G));   // before the session: kept by a cancel
        var session = s.Rebinding.BeginSession();
        s.Rebinding.Session.Should().BeSameAs(session);

        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        s.Rebinding.Clear("fire_key");
        s.KeyOf("jump_key").Should().Be(Key.J, "every read previews the change");
        s.User.Prompts.Text(s.Jump).Should().Be("J");
        session.HasChanges.Should().BeTrue();
        session.GetChangedSlots().Should().Equal("fire_key", "jump_key");

        bool? committed = null;
        session.Ended += c => committed = c;
        session.Cancel().Should().BeTrue();
        committed.Should().BeFalse();
        session.IsOpen.Should().BeFalse();
        s.Rebinding.Session.Should().BeNull();
        s.KeyOf("jump_key").Should().Be(Key.Space);
        s.KeyOf("fire_key").Should().Be(Key.G);
        s.User.Profiles.Current.HasOverride("jump_key").Should().BeFalse("a slot that had no override has none again");
        session.Cancel().Should().BeFalse();
    }

    [Fact]
    public void Commit_KeepsTheChanges()
    {
        using var s = new Setup();
        var session = s.Rebinding.BeginSession();
        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        bool? committed = null;
        session.Ended += c => committed = c;
        session.Commit().Should().BeTrue();
        committed.Should().BeTrue();
        s.KeyOf("jump_key").Should().Be(Key.J);
        session.Undo().Should().BeFalse("an ended session changes nothing");
        session.Commit().Should().BeFalse();
    }

    [Fact]
    public void Undo_TakesBackOneChangeAtATime_ConflictSwapsIncluded()
    {
        using var s = new Setup();
        var session = s.Rebinding.BeginSession();
        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        s.Rebinding.Rebind("fire_key", InputSource.ForKey(Key.J), RebindConflictPolicy.Swap);   // fire takes J, jump gets F
        s.KeyOf("jump_key").Should().Be(Key.F);
        s.User.Settings.SetValue("sensitivity", 2.0);   // a setting is not a rebind: no step
        session.UndoCount.Should().Be(2);

        session.Undo().Should().BeTrue();
        s.KeyOf("fire_key").Should().Be(Key.F, "the swap is one step, both slots with it");
        s.KeyOf("jump_key").Should().Be(Key.J);
        session.Undo().Should().BeTrue();
        s.KeyOf("jump_key").Should().Be(Key.Space);
        session.Undo().Should().BeFalse();
        session.HasChanges.Should().BeFalse();
        session.IsOpen.Should().BeTrue();
        session.Commit();
    }

    [Fact]
    public void ACaptureHandle_IsOwned_ReportsHowItEnded_AndIsReplacedByTheNextOne()
    {
        using var s = new Setup();
        s.Rebinding.BeginCapture("no_such_slot").Should().BeNull();
        s.Rebinding.BeginCapture("jump_key", part: 3).Should().BeNull();

        var first = s.Rebinding.BeginCapture("jump_key");
        var firstEnded = new List<RebindCaptureCancelReason>();
        first.Canceled += reason => firstEnded.Add(reason);
        first.IsWaiting.Should().BeTrue();
        first.Id.Should().Be("jump_key");
        first.Part.Should().Be(-1);

        var second = s.Rebinding.BeginCapture("fire_key");   // another screen's capture: the first one is replaced
        first.Status.Should().Be(RebindCaptureStatus.Replaced);
        firstEnded.Should().Equal(RebindCaptureCancelReason.Replaced);
        first.Cancel().Should().BeFalse("it already ended, and must not cancel the second");
        second.IsWaiting.Should().BeTrue();

        InputSource completed = null;
        second.Completed += source => completed = source;
        s.User.Feed(Tests.Rig.KeyEvent(Key.K, true)).Should().BeTrue();
        second.Status.Should().Be(RebindCaptureStatus.Captured);
        completed.Key.Should().Be(Key.K);
        second.Source.Key.Should().Be(Key.K);
        second.Source.Should().NotBeSameAs(second.Source, "a copy each time");
        second.Result.Applied.Should().BeTrue();
        s.KeyOf("fire_key").Should().Be(Key.K);
        s.KeyOf("jump_key").Should().Be(Key.Space);
        firstEnded.Should().HaveCount(1, "an ended capture signals once");

        var canceled = s.Rebinding.BeginCapture("jump_key");
        canceled.Cancel().Should().BeTrue();
        canceled.Status.Should().Be(RebindCaptureStatus.Canceled);
        s.Rebinding.IsCapturing.Should().BeFalse();

        var timed = s.Rebinding.BeginCapture("jump_key", new CaptureOptions { TimeoutSeconds = 0.5 });
        timed.TimeoutSeconds.Should().Be(0.5);
        s.Rig.Tick(3, 0.1);
        timed.Elapsed.Should().BeApproximately(0.3, 1e-9);
        timed.Remaining.Should().BeApproximately(0.2, 1e-9);
        s.Rig.Tick(3, 0.1);
        timed.Status.Should().Be(RebindCaptureStatus.TimedOut);
        timed.Remaining.Should().Be(0);
        s.Rebinding.LastCaptureTimedOut.Should().BeTrue();

        var session = s.Rebinding.BeginSession();
        var inSession = s.Rebinding.BeginCapture("jump_key");
        session.Cancel();   // ending the session cancels a capture still waiting
        inSession.Status.Should().Be(RebindCaptureStatus.Canceled);

        var scripted = s.Rebinding.Call("begin_capture", "jump_key", default(Variant), -1).AsGodotObject() as RebindCapture;
        scripted.Should().NotBeNull();
        scripted.Call("is_waiting").AsBool().Should().BeTrue();
        s.User.Feed(Tests.Rig.KeyEvent(Key.L, true));
        scripted.Call("get_status").AsInt32().Should().Be((int)RebindCaptureStatus.Captured);
        scripted.Call("is_applied").AsBool().Should().BeTrue();
        ((InputSource)scripted.Call("get_source").AsGodotObject()).Key.Should().Be(Key.L);

        var open = s.Rebinding.BeginCapture("jump_key");
        s.User.Close();
        open.Status.Should().Be(RebindCaptureStatus.Canceled, "its user is gone");
        open.IsWaiting.Should().BeFalse();
    }

    [Fact]
    public void ACaptureCancelListener_ReadsTheHandlesFinalStatus()
    {
        using var s = new Setup();
        var seen = new List<string>();
        RebindCapture handle = null;
        s.Rebinding.RebindCaptureCanceled += (id, reason)
            => seen.Add($"user {reason} {handle.Status} {handle.IsWaiting} {s.Rebinding.CurrentCapture == null}");
        void Begin(CaptureOptions options = null)
        {
            handle = s.Rebinding.BeginCapture("jump_key", options);
            var mine = handle;
            mine.Canceled += reason => seen.Add($"handle {reason} {mine.Status} {mine.IsWaiting}");
        }

        Begin(new CaptureOptions { TimeoutSeconds = 0.05 });
        s.Rig.Tick(5, 0.1);
        Begin();
        s.User.Feed(Rig.KeyEvent(Key.Escape, true)).Should().BeTrue();
        Begin();
        handle.Cancel().Should().BeTrue();
        Begin();
        s.Rebinding.ForceCancelCapture();
        Begin();
        var first = handle;
        s.Rebinding.BeginCapture("fire_key").Should().NotBeNull();
        handle = first;   // the user's listener reads the one replaced
        s.Rebinding.ForceCancelCapture();
        seen.Should().Equal(
            "user TimedOut TimedOut False True", "handle TimedOut TimedOut False",
            "user CancelInput Canceled False True", "handle CancelInput Canceled False",
            "user CanceledByCode Canceled False True", "handle CanceledByCode Canceled False",
            "user CanceledByCode Canceled False True", "handle CanceledByCode Canceled False",
            "user Replaced Replaced False True", "handle Replaced Replaced False",
            "user CanceledByCode Replaced False True");   // fire_key's capture, forced: it has no handle listener here
        s.Rebinding.LastCaptureTimedOut.Should().BeFalse();
        seen.Clear();
        var session = s.Rebinding.BeginSession();
        Begin();
        session.Cancel();
        Begin();
        s.User.Close();   // the user is closing: only the handle hears of it

        seen.Should().Equal(
            "user SessionEnded Canceled False True", "handle SessionEnded Canceled False",
            "handle UserClosed Canceled False");
    }

    [Fact]
    public void ACaptureCompletionListener_ReadsTheHandlesFinalResult()
    {
        using var s = new Setup();
        var seen = new List<string>();
        RebindCapture handle = null;
        s.Rebinding.RebindCaptured += (id, source) => seen.Add($"captured {handle.Status} {handle.Result?.Applied} {handle.Source?.Key}");
        s.Rebinding.RebindCompleted += result => seen.Add($"completed {handle.Status} {handle.Result?.Applied}");
        handle = s.Rebinding.BeginCapture("jump_key");
        handle.Completed += source => seen.Add($"handle {handle.Status} {handle.Result?.Applied}");
        s.User.Feed(Rig.KeyEvent(Key.K, true)).Should().BeTrue();
        seen.Should().Equal("captured Captured True K", "completed Captured True", "handle Captured True");
    }

    [Fact]
    public void ACapture_IsOneStep_AndACanceledCaptureIsNone()
    {
        using var s = new Setup();
        var session = s.Rebinding.BeginSession();
        s.Rebinding.StartCapture("jump_key").Should().BeTrue();
        s.User.Feed(Tests.Rig.KeyEvent(Key.Escape, true));   // canceled
        session.UndoCount.Should().Be(0);

        s.Rebinding.StartCapture("jump_key");
        s.User.Feed(Tests.Rig.KeyEvent(Key.K, true)).Should().BeTrue();
        s.KeyOf("jump_key").Should().Be(Key.K);
        session.UndoCount.Should().Be(1);
        session.Undo();
        s.KeyOf("jump_key").Should().Be(Key.Space);
        session.Cancel();
    }

    [Fact]
    public void CompositeParts_AreUndone_AndACommittedPartIsSavedWithTheProfile()
    {
        using var s = new Setup();
        var session = s.Rebinding.BeginSession();
        s.Rebinding.RebindPart("move_keys", 0, InputSource.ForKey(Key.Up)).Applied.Should().BeTrue();
        s.Rebinding.RebindPart("move_keys", 3, InputSource.ForKey(Key.Right)).Applied.Should().BeTrue();
        session.Undo();
        var current = s.Rebinding.GetSlot("move_keys").CurrentSource;
        current.UpKey.Should().Be(Key.Up);
        current.PositiveKey.Should().Be(Key.D, "the second part's change was undone, the first's kept");
        session.Commit();

        var saved = InputProfile.FromJson(s.User.Profiles.Current.ToJson());
        saved.TryGetOverride("move_keys", out var reloaded).Should().BeTrue();
        reloaded.UpKey.Should().Be(Key.Up);
        reloaded.PositiveKey.Should().Be(Key.D);
    }

    [Fact]
    public void ClosingTheSettingsScreen_CancelsIt_UnlessCommitted()
    {
        using var s = new Setup();
        var tree = (SceneTree)Engine.GetMainLoop();
        var screen = new Control();
        tree.Root.AddChild(screen);
        var session = s.Rebinding.BeginSession(screen);
        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        tree.Root.RemoveChild(screen);
        session.IsOpen.Should().BeFalse();
        s.KeyOf("jump_key").Should().Be(Key.Space);

        tree.Root.AddChild(screen);
        var kept = s.Rebinding.BeginSession(screen);
        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        kept.Commit();
        tree.Root.RemoveChild(screen);
        s.KeyOf("jump_key").Should().Be(Key.J, "a committed session is not canceled by the screen closing");
        screen.Free();
    }

    [Fact]
    public void OneAtATime_AndItEndsKeepingChanges_WhenTheProfileIsReplacedOrTheUserCloses()
    {
        using var s = new Setup();
        var session = s.Rebinding.BeginSession();
        Assert.Throws<InvalidOperationException>(() => s.Rebinding.BeginSession());

        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        s.User.Profiles.Current = new InputProfile();   // another profile: the session no longer applies
        session.IsOpen.Should().BeFalse();
        session.Cancel().Should().BeFalse("it ended by itself");

        var next = s.Rebinding.BeginSession();
        s.User.Close();
        next.IsOpen.Should().BeFalse();
        next.Cancel().Should().BeFalse();
    }

    [Fact]
    public void ItEnds_TheMomentTheProfileIsReplacedOrTheUserCloses_WithoutBeingReadAgain()
    {
        using var s = new Setup();
        var session = s.Rebinding.BeginSession();
        var ends = new List<bool>();
        session.Ended += committed => ends.Add(committed);
        var profile = s.User.Profiles.Current;
        s.User.Profiles.Current = new InputProfile();
        ends.Should().Equal(true);
        InputRebindSession.OpenOn(profile).Should().BeNull("it let go of the old profile");

        var next = s.Rebinding.BeginSession();
        next.Ended += committed => ends.Add(committed);
        s.User.Close();
        ends.Should().Equal(true, true);
    }

    [Fact]
    public void EndingIt_CancelsAPendingCapture_SoALaterKeyChangesNothing()
    {
        foreach (bool commit in new[] { false, true })
        {
            using var s = new Setup();
            var session = s.Rebinding.BeginSession();
            var canceled = new List<string>();
            s.Rebinding.RebindCaptureCanceled += (id, reason) => { reason.Should().Be(RebindCaptureCancelReason.SessionEnded); canceled.Add(id); };
            s.Rebinding.StartCapture("jump_key").Should().BeTrue();
            if (commit) session.Commit();
            else session.Cancel();
            s.Rebinding.IsCapturing.Should().BeFalse();
            canceled.Should().Equal("jump_key");

            s.User.Feed(Rig.KeyEvent(Key.K, true));
            s.Rig.Tick();
            s.KeyOf("jump_key").Should().Be(Key.Space, commit ? "after a commit" : "after a cancel");
        }
    }

    [Fact]
    public void EndingByItself_AlsoCancelsAPendingCapture()
    {
        using var s = new Setup();
        s.Rebinding.BeginSession();
        var canceled = new List<string>();
        s.Rebinding.RebindCaptureCanceled += (id, reason) => { reason.Should().Be(RebindCaptureCancelReason.SessionEnded); canceled.Add(id); };
        s.Rebinding.StartCapture("jump_key").Should().BeTrue();
        s.User.Profiles.Current = new InputProfile();   // a load: the runtime goes on, with the new profile
        s.Rebinding.IsCapturing.Should().BeFalse();
        canceled.Should().Equal("jump_key");
        s.User.Feed(Rig.KeyEvent(Key.K, true));
        s.Rig.Tick();
        s.User.Profiles.Current.HasOverride("jump_key").Should().BeFalse("the key changed nothing in the new profile");

        s.Rebinding.BeginSession();
        s.Rebinding.StartCapture("jump_key").Should().BeTrue();
        s.User.Close();   // ends it too, without a throw
        s.Rebinding.Session.Should().BeNull();
    }

    [Fact]
    public void AChangedHandlerThatReplacesTheProfileOrClosesTheUser_DuringARestore_EndsItCleanly()
    {
        using var s = new Setup();
        var session = s.Rebinding.BeginSession();
        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        var original = s.User.Profiles.Current;
        var ends = new List<bool>();
        session.Ended += committed => ends.Add(committed);
        void Replace()
        {
            original.Changed -= Replace;
            s.User.Profiles.Current = new InputProfile();
        }
        original.Changed += Replace;
        session.Cancel().Should().BeTrue();
        ends.Should().Equal(true);   // ended by the replacement, once
        original.HasOverride("jump_key").Should().BeFalse("the restore finished on the profile it began on");

        var next = s.Rebinding.BeginSession();
        s.Rebinding.Rebind("fire_key", InputSource.ForKey(Key.G));
        var current = s.User.Profiles.Current;
        void Close()
        {
            current.Changed -= Close;
            s.User.Close();
        }
        current.Changed += Close;
        next.Undo().Should().BeTrue();
        next.IsOpen.Should().BeFalse();
    }

    [Fact]
    public void WhileItPutsRebindsBack_UndoCommitAndCancel_Throw()
    {
        using var s = new Setup();
        var session = s.Rebinding.BeginSession();
        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        s.Rebinding.Rebind("fire_key", InputSource.ForKey(Key.G));
        var refused = new List<string>();
        void Nested()
        {
            foreach (var (name, call) in new (string, Func<bool>)[] { ("undo", session.Undo), ("commit", session.Commit), ("cancel", session.Cancel) })
            {
                try { call(); }
                catch (InvalidOperationException) { refused.Add(name); }
            }
        }
        s.User.Profiles.Current.Changed += Nested;
        session.Undo().Should().BeTrue();
        refused.Should().Equal("undo", "commit", "cancel");
        session.IsOpen.Should().BeTrue();
        s.KeyOf("fire_key").Should().Be(Key.F);

        refused.Clear();
        session.Cancel().Should().BeTrue();
        refused.Should().Equal("undo", "commit", "cancel");
        session.IsOpen.Should().BeFalse();
        s.KeyOf("jump_key").Should().Be(Key.Space);
        s.User.Profiles.Current.Changed -= Nested;
    }

    [Fact]
    public void UsersSharingAProfile_HaveOneSessionOnItAtATime()
    {
        using var s = new Setup();
        var other = s.Rig.Host.CreateUser(InputRoute.Manual());
        other.Profiles.Current = s.User.Profiles.Current;
        var session = s.Rebinding.BeginSession();
        Assert.Throws<InvalidOperationException>(() => other.Rebinding.BeginSession());
        other.Profiles.Current.SetOverride("jump_key", InputSource.ForKey(Key.J));   // the other user's change, on the shared profile
        session.GetChangedSlots().Should().Equal("jump_key");
        session.Cancel();
        s.KeyOf("jump_key").Should().Be(Key.Space);

        other.Rebinding.BeginSession().Should().NotBeNull("the first ended");
        other.Close();
    }

    [Fact]
    public void TheScreenClosingDuringAnUndo_CancelsItOnceTheUndoIsDone()
    {
        using var s = new Setup();
        var tree = (SceneTree)Engine.GetMainLoop();
        var screen = new Control();
        tree.Root.AddChild(screen);
        var session = s.Rebinding.BeginSession(screen);
        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        s.Rebinding.Rebind("fire_key", InputSource.ForKey(Key.G));
        var profile = s.User.Profiles.Current;
        void Close()
        {
            profile.Changed -= Close;
            tree.Root.RemoveChild(screen);   // the screen goes from a Changed handler, mid-undo
        }
        profile.Changed += Close;
        session.Undo().Should().BeTrue();
        session.IsOpen.Should().BeFalse("canceled when the screen left");
        s.KeyOf("jump_key").Should().Be(Key.Space);
        s.KeyOf("fire_key").Should().Be(Key.F);
        screen.Free();
    }

    [Fact]
    public void HasChanges_FollowsEveryChange_WithoutTheProfileBeingCopied()
    {
        using var s = new Setup();
        var session = s.Rebinding.BeginSession();
        session.HasChanges.Should().BeFalse();
        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        session.HasChanges.Should().BeTrue();
        session.GetChangedSlots().Should().Equal("jump_key");
        session.Undo();
        session.HasChanges.Should().BeFalse();
        session.GetChangedSlots().Should().BeEmpty();
    }

    [Fact]
    public void DisposingIt_Cancels()
    {
        using var s = new Setup();
        using (s.Rebinding.BeginSession())
            s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        s.KeyOf("jump_key").Should().Be(Key.Space);
        s.Rebinding.Session.Should().BeNull();
    }

    [Fact]
    public void GDScript_BeginsUndoesAndCommits()
    {
        using var s = new Setup();
        var rebinding = s.Rebinding;
        var session = rebinding.Call("begin_session", default(Variant)).AsGodotObject();
        session.Should().BeOfType<InputRebindSession>();
        rebinding.Call("get_session").AsGodotObject().Should().BeSameAs(session);
        rebinding.Call("begin_session", default(Variant)).AsGodotObject().Should().BeNull("one is open");

        rebinding.Call("rebind", "jump_key", "key:j", 0, 0);
        rebinding.Call("rebind", "fire_key", "key:g", 0, 0);
        session.Call("is_open").AsBool().Should().BeTrue();
        session.Call("has_changes").AsBool().Should().BeTrue();
        session.Call("get_undo_count").AsInt32().Should().Be(2);
        session.Call("get_changed_slots").AsStringArray().Should().Equal("fire_key", "jump_key");
        session.Call("undo").AsBool().Should().BeTrue();
        session.Call("commit").AsBool().Should().BeTrue();
        session.Call("cancel").AsBool().Should().BeFalse();
        session.Call("get_user").AsGodotObject().Should().BeSameAs(s.User);
        s.KeyOf("jump_key").Should().Be(Key.J);
        s.KeyOf("fire_key").Should().Be(Key.F);
    }
}
