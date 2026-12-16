using System.Collections.Generic;
using UnityEngine;

namespace Race
{
    /// <summary>
    /// Smooth movement for karts we do not control: keeps a short history of server
    /// snapshots and renders slightly in the past, between two known snapshots.
    /// </summary>
    public sealed class SnapshotInterpolator
    {
        struct Snapshot
        {
            public double Time;
            public KartState State;
        }

        const int MaxSnapshots = 32;

        readonly List<Snapshot> snapshots = new(MaxSnapshots);

        public int Count => snapshots.Count;

        public void Add(double serverTime, in KartState state)
        {
            if (snapshots.Count > 0 && serverTime <= snapshots[^1].Time) return; // out of order

            snapshots.Add(new Snapshot { Time = serverTime, State = state });
            if (snapshots.Count > MaxSnapshots)
            {
                snapshots.RemoveAt(0);
            }
        }

        public void Clear() => snapshots.Clear();

        public bool TrySample(double renderTime, float maxExtrapolation, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            if (snapshots.Count == 0) return false;

            Snapshot first = snapshots[0];
            if (renderTime <= first.Time)
            {
                position = first.State.Position;
                rotation = first.State.Rotation;
                return true;
            }

            Snapshot last = snapshots[^1];
            if (renderTime >= last.Time)
            {
                // Newer than anything we have: extrapolate a little, then hold.
                float ahead = Mathf.Min((float)(renderTime - last.Time), maxExtrapolation);
                position = last.State.Position + last.State.Velocity * ahead;
                rotation = last.State.Rotation;
                return true;
            }

            for (int i = snapshots.Count - 2; i >= 0; i--)
            {
                Snapshot from = snapshots[i];
                if (from.Time > renderTime) continue;

                Snapshot to = snapshots[i + 1];
                float t = (float)((renderTime - from.Time) / (to.Time - from.Time));
                position = Vector3.Lerp(from.State.Position, to.State.Position, t);
                rotation = Quaternion.Slerp(from.State.Rotation, to.State.Rotation, t);

                // Snapshots older than "from" are no longer needed
                if (i > 0) snapshots.RemoveRange(0, i);
                return true;
            }

            return false; // not reached: renderTime is between first and last
        }
    }
}
