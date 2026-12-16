using System.Collections.Generic;
using UnityEngine;

namespace Race
{
    /// <summary>
    /// Server side input queue for one client-owned kart. Inputs arrive in redundant,
    /// possibly out-of-order batches; each tick the server consumes exactly one.
    /// </summary>
    public sealed class ServerInputBuffer
    {
        readonly Queue<KartInput> queue = new();
        readonly int maxQueued;

        int newestReceivedTick = -1;
        KartInput current;

        public ServerInputBuffer(int maxQueued = 6)
        {
            this.maxQueued = maxQueued;
        }

        /// <summary>Tick of the input used in the last <see cref="Next"/> call.</summary>
        public int LastProcessedTick => current.Tick;

        public void Receive(KartInput[] batch)
        {
            if (batch == null) return;

            foreach (KartInput input in batch)
            {
                if (input.Tick <= newestReceivedTick) continue; // already have it

                queue.Enqueue(Sanitize(input));
                newestReceivedTick = input.Tick;
            }

            // If the client got too far ahead (lag spike), drop the oldest inputs
            // instead of letting latency build up.
            while (queue.Count > maxQueued)
            {
                queue.Dequeue();
            }
        }

        /// <summary>
        /// Returns the input for this tick. When nothing new has arrived the last input is
        /// repeated and <paramref name="isNew"/> is false.
        /// </summary>
        public KartInput Next(out bool isNew)
        {
            isNew = queue.Count > 0;
            if (isNew)
            {
                current = queue.Dequeue();
            }

            return current;
        }

        // Never trust the client: clamp the stick so a modified client cannot drive faster.
        static KartInput Sanitize(KartInput input)
        {
            input.Move = Vector2.ClampMagnitude(input.Move, Mathf.Sqrt(2f));
            input.Move.x = Mathf.Clamp(input.Move.x, -1f, 1f);
            input.Move.y = Mathf.Clamp(input.Move.y, -1f, 1f);
            return input;
        }
    }
}
