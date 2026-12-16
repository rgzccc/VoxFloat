using VoxFloat.Audio;

namespace VoxFloat.Rooms;

/// <summary>Lives on the UI dispatcher. Sharing is a distinct, non-persistent microphone-only opt-in.</summary>
internal sealed class RoomPublisher(Action<RoomCaption> send)
{
    private long _sentence;
    private int _revision;
    private int _sharedEpoch;
    private bool _open, _skip;
    private double _next;
    private RoomCaption? _pending;
    private RoomLook? _look;
    internal bool Sharing { get; private set; }
    internal bool Pending => _pending != null;
    internal bool SharedDraft => Sharing && _look != null;

    internal void SetSharing(bool enabled, int epoch = 0)
    {
        if (Sharing == enabled) return;
        Sharing = enabled;
        _sharedEpoch = epoch;
        // Never reveal text spoken before consent, including a cumulative partial that began while muted.
        _skip = _open;
        _look = null;
        _pending = null;
    }

    internal void StopUtterance()
    {
        _open = _skip = false;
        _pending = null;
        _look = null;
    }

    internal void Offer(Transcript transcript, Preferences preferences, bool microphone, double now)
    {
        _open = !transcript.Final;
        // A later epoch can also be opened by OBS, without changing room consent.
        if (!microphone || !Sharing || _skip || transcript.CaptureEpoch < _sharedEpoch)
        {
            _skip = _open;
            _pending = null;
            _look = null;
            return;
        }
        if (_look == null)
        {
            _look = RoomLook.From(preferences);
            ++_sentence;
            _revision = 0;
            _next = now;
        }
        _pending = RoomCaption.Create(_sentence, ++_revision, transcript, _look);
        if (transcript.Final)
        {
            _look = null;
            _next = now;
        }
        Flush(now);
    }

    internal void Flush(double now)
    {
        if (!Sharing || _pending == null || now < _next) return;
        var packet = _pending;
        _pending = null;
        _next = now + .125;
        if (packet.Valid()) send(packet);
    }

    // The explicit sample action is independent of the microphone switch and never includes a user's speech.
    internal RoomCaption Sample(Preferences preferences)
    {
        if (_open) throw new InvalidOperationException("Cannot insert a sample in an active sentence.");
        return RoomCaption.Create(++_sentence, 1, new("你好，听见我的字幕了吗？", true), RoomLook.From(preferences));
    }
}
