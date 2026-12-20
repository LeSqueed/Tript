// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

namespace Tript.Desktop.Player;

// Passes finished video frames from mpv's render thread to the compositor thread, which draws the
// shared texture in place instead of copying it. Neither side waits for the other: the producer
// never renders into the frame on screen (the compositor may draw it again at any time) or the one
// queued to replace it, and the compositor only ever shows a frame newer than the one it has.
internal sealed class FrameHandoff<T> where T : class
{
    private readonly object _gate = new();
    private readonly Dictionary<T, long> _written = new(ReferenceEqualityComparer.Instance);
    private T? _drawing;
    private T? _queued;
    private T? _shown;
    private long _queuedSequence;
    private long _shownSequence;
    private long _sequence;

    // Producer: the free slot written longest ago, now being drawn; null when every slot is taken.
    public T? BeginDraw(IReadOnlyList<T> ring)
    {
        lock (_gate)
        {
            T? best = null;
            var bestSequence = long.MaxValue;
            foreach (var slot in ring)
            {
                if (ReferenceEquals(slot, _shown) || ReferenceEquals(slot, _queued))
                    continue;
                var sequence = _written.GetValueOrDefault(slot);
                if (sequence < bestSequence)
                {
                    best = slot;
                    bestSequence = sequence;
                }
            }
            _drawing = best;
            return best;
        }
    }

    // Producer: the frame in slot is complete and may be offered to the compositor.
    public void EndDraw(T slot)
    {
        lock (_gate)
        {
            _drawing = null;
            _written[slot] = ++_sequence;
        }
    }

    // Producer: the slot could not be drawn into and keeps its earlier frame.
    public void CancelDraw()
    {
        lock (_gate)
            _drawing = null;
    }

    // Compositor: a slot was announced. Its frame is queued unless the producer is drawing into it
    // again (a later announcement follows) or something at least as new is already queued or shown.
    public bool Offer(T slot)
    {
        lock (_gate)
        {
            if (ReferenceEquals(slot, _drawing) || !_written.TryGetValue(slot, out var sequence) ||
                sequence <= _shownSequence || sequence <= _queuedSequence)
                return false;
            _queued = slot;
            _queuedSequence = sequence;
            return true;
        }
    }

    // Compositor, when drawing: the queued frame replaces the shown one. Null until a frame arrives.
    public T? Show()
    {
        lock (_gate)
        {
            if (_queued is not null)
            {
                _shown = _queued;
                _shownSequence = _queuedSequence;
                _queued = null;
            }
            return _shown;
        }
    }

    // A replaced ring: its slots are never offered again. The shown one stays shown until a frame of
    // the new ring replaces it.
    public void Forget(IEnumerable<T> slots)
    {
        lock (_gate)
        {
            foreach (var slot in slots)
            {
                _written.Remove(slot);
                if (ReferenceEquals(slot, _queued))
                    _queued = null;
            }
        }
    }

    public bool IsShown(T slot)
    {
        lock (_gate)
            return ReferenceEquals(slot, _shown);
    }

    public void Clear()
    {
        lock (_gate)
        {
            _written.Clear();
            _drawing = _queued = _shown = null;
        }
    }
}
