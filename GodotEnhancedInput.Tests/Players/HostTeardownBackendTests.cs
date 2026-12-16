using System.Threading;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// #153: freeing the host tears each backend down as <see cref="EnhancedInput.RemoveBackend"/> does (docs/backends.md,
/// Lifecycle: "Freeing the host does the same"; Threads: the attachment ends before <c>Detached</c> is called, its
/// token canceled and every post through it refused). The first two tests were the known-defect reproductions
/// (<c>KnownDefects/BackendLifecycleKnownDefects</c>), promoted unchanged once the defect was fixed. Every wait for a
/// backend thread here is bounded, so a regression fails the test instead of hanging the runner.
/// </summary>
[Collection("Godot")]
public sealed class HostTeardownBackendTests
{
    private static readonly TimeSpan ThreadStop = TimeSpan.FromSeconds(3);

    private sealed class Reader : InputBackend
    {
        public override string Name => "teardown reader";
        public BackendAttachment AtAttach;
        public bool TokenCanceledInDetached;
        public bool AttachmentActiveInDetached = true;
        public int Detaches;
        public InputDeviceInfo Device;

        public override void Attached()
        {
            AtAttach = Attachment;
            Device = AddDevice("teardown", 0, "Teardown", "teardown-guid");
        }

        public override void Detached()
        {
            Detaches++;
            TokenCanceledInDetached = AtAttach.Token.IsCancellationRequested;
            AttachmentActiveInDetached = AtAttach.IsActive;
        }

        public bool Later(Action write) => Post(write);
        public int Waiting => PendingPosts;
    }

    // The reader-thread backend of docs/backends.md, "Threads": the thread takes its attachment along, posts through
    // it and stops when its token is canceled; Detached joins it ("the token is already canceled"). The join is bounded.
    private sealed class ThreadedReader : InputBackend
    {
        private readonly string _type;
        public ThreadedReader(string type) => _type = type;
        public override string Name => $"threaded reader {_type}";
        public BackendAttachment AtAttach;
        public Thread ReaderThread;
        public bool Joined;
        public int Detaches;
        public bool ThrowInDetached;
        public InputDeviceInfo Device;

        public override void Attached()
        {
            var attachment = Attachment;
            AtAttach = attachment;
            Device = AddDevice(_type, 0, "Threaded", $"{_type}-guid");
            ReaderThread = new Thread(() =>
            {
                while (!attachment.Token.IsCancellationRequested)
                {
                    attachment.Post(() => { });
                    Thread.Sleep(1);
                }
            })
            { IsBackground = true, Name = Name };
            ReaderThread.Start();
        }

        public override void Detached()
        {
            Detaches++;
            Joined = ReaderThread.Join(ThreadStop);
            if (ThrowInDetached) throw new InvalidOperationException("Detached failed on purpose");
        }
    }

    [Fact]
    public void FreeingTheHost_EndsTheBackendsAttachment_BeforeDetached()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var backend = new Reader();
        host.AddBackend(backend);
        host.Free();
        backend.Detaches.Should().Be(1);
        backend.TokenCanceledInDetached.Should().BeTrue("Detached may join a reader thread that stops on the token");
        backend.AttachmentActiveInDetached.Should().BeFalse();
        backend.AtAttach.IsActive.Should().BeFalse();
        backend.Later(() => { }).Should().BeFalse("nothing is attached any more");
        backend.Host.Should().BeNull();
    }

    // The same contract: freeing the host disconnects each of the backend's devices, as RemoveBackend does.
    [Fact]
    public void FreeingTheHost_DisconnectsTheBackendsDevices()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var backend = new Reader();
        host.AddBackend(backend);
        var device = backend.Device;
        host.Free();
        device.IsDeviceConnected.Should().BeFalse();
        device.Backend.Should().BeNull();
    }

    [Fact]
    public void FreeingTheHost_LetsTheDocumentedReaderThreadStop_AndRefusesItsLatePosts()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var backend = new ThreadedReader("teardown_threaded");
        host.AddBackend(backend);
        Thread.Sleep(20);   // the thread is posting
        host.Free();
        try
        {
            backend.Detaches.Should().Be(1);
            backend.Joined.Should().BeTrue("the reader thread stops on its canceled token, so Detached can join it");
            backend.AtAttach.Token.IsCancellationRequested.Should().BeTrue();
            backend.AtAttach.IsActive.Should().BeFalse();
            backend.AtAttach.Post(() => { }).Should().BeFalse("a post through the ended attachment cannot reach a freed host");
            backend.Device.IsDeviceConnected.Should().BeFalse();
            backend.Host.Should().BeNull();
        }
        finally { backend.ReaderThread.Join(ThreadStop); }
    }

    [Fact]
    public void FreeingTheHost_WithTwoBackends_TheFirstFailingInDetached_TearsBothDown()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var first = new ThreadedReader("teardown_first") { ThrowInDetached = true };
        var second = new ThreadedReader("teardown_second");
        host.AddBackend(first);
        host.AddBackend(second);
        Thread.Sleep(20);
        host.Free();   // the first's failure is logged; the second is still torn down
        try
        {
            foreach (var backend in new[] { first, second })
            {
                backend.Detaches.Should().Be(1, backend.Name);
                backend.Joined.Should().BeTrue(backend.Name);
                backend.AtAttach.IsActive.Should().BeFalse(backend.Name);
                backend.AtAttach.Post(() => { }).Should().BeFalse(backend.Name);
                backend.Device.IsDeviceConnected.Should().BeFalse(backend.Name);
                backend.Device.Backend.Should().BeNull(backend.Name);
                backend.Host.Should().BeNull(backend.Name);
            }
        }
        finally
        {
            first.ReaderThread.Join(ThreadStop);
            second.ReaderThread.Join(ThreadStop);
        }
    }

    [Fact]
    public void FreeingTheHost_RunsNoPostThatWasStillWaiting()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var backend = new Reader();
        host.AddBackend(backend);
        bool ran = false;
        backend.Later(() => ran = true).Should().BeTrue();
        host.Free();
        ran.Should().BeFalse("what waited is dropped with the attachment, never run against a freed host");
        backend.Waiting.Should().Be(0);
    }

    // The disconnection is announced as RemoveBackend announces it, once per device, to handlers that are still alive.
    [Fact]
    public void FreeingTheHost_AnnouncesEachDisconnectionOnce()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var backend = new Reader();
        host.AddBackend(backend);
        var device = backend.Device;
        var seen = new List<(InputDeviceInfo Device, bool Connected)>();
        host.DeviceConnectionChanged += (d, connected) => seen.Add((d, connected));
        host.Free();
        seen.Should().Equal((device, false));
    }
}
