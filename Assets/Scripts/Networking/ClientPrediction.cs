using UnityEngine;

namespace Race
{
    /// <summary>
    /// Client side of prediction: remembers what we sent and what we predicted for each tick,
    /// and decides when the server disagrees enough that we must rewind and replay.
    /// </summary>
    public sealed class ClientPrediction
    {
        const int BufferSize = 1024;

        readonly CircularBuffer<KartInput> inputs = new(BufferSize);
        readonly CircularBuffer<KartState> states = new(BufferSize);

        KartState latestServerState = new KartState { Tick = -1 };
        bool hasUnprocessedServerState;
        int lastRecordedTick = -1;

        public float PositionTolerance { get; set; } = 0.25f;
        public float RotationTolerance { get; set; } = 5f;

        public int Corrections { get; private set; }
        public KartState LatestServerState => latestServerState;

        public void RecordInput(in KartInput input)
        {
            inputs.Add(input, input.Tick);
            lastRecordedTick = Mathf.Max(lastRecordedTick, input.Tick);
        }

        public void RecordState(in KartState state) => states.Add(state, state.Tick);

        public bool TryGetInput(int tick, out KartInput input)
        {
            input = inputs.Get(tick);
            return input.Tick == tick;
        }

        /// <summary>Fills <paramref name="batch"/> with the newest inputs, oldest first.</summary>
        public int CopyRecentInputs(KartInput[] batch)
        {
            int count = 0;
            int first = lastRecordedTick - batch.Length + 1;

            for (int tick = first; tick <= lastRecordedTick; tick++)
            {
                if (TryGetInput(tick, out KartInput input))
                {
                    batch[count++] = input;
                }
            }

            return count;
        }

        public void OnServerState(in KartState state)
        {
            if (state.Tick <= latestServerState.Tick) return; // old or duplicate (unreliable channel)

            latestServerState = state;
            hasUnprocessedServerState = true;
        }

        /// <summary>
        /// Returns true when the latest server state does not match what we predicted for
        /// that tick. The caller should then apply it and replay the inputs after it.
        /// </summary>
        public bool NeedsCorrection(out KartState serverState)
        {
            serverState = latestServerState;
            if (!hasUnprocessedServerState) return false;
            hasUnprocessedServerState = false;

            KartState predicted = states.Get(serverState.Tick);
            if (predicted.Tick != serverState.Tick)
            {
                // No prediction for that tick (too old or we just spawned): trust the server.
                Corrections++;
                return true;
            }

            bool positionOff = Vector3.Distance(predicted.Position, serverState.Position) > PositionTolerance;
            bool rotationOff = Quaternion.Angle(predicted.Rotation, serverState.Rotation) > RotationTolerance;

            if (!positionOff && !rotationOff) return false;

            Corrections++;
            return true;
        }
    }
}
