using System;
using Unity.Netcode;
using UnityEngine;

namespace Race
{
    /// <summary>
    /// One tick of driver input. Values are quantized when the input is created, so the
    /// client predicts with exactly the same numbers the server will receive.
    /// </summary>
    public struct KartInput : INetworkSerializable, IEquatable<KartInput>
    {
        const float AxisScale = 127f;

        public int Tick;
        public Vector2 Move;
        public bool Brake;

        public static KartInput Create(int tick, Vector2 move, bool brake)
        {
            return new KartInput
            {
                Tick = tick,
                Move = new Vector2(Dequantize(Quantize(move.x)), Dequantize(Quantize(move.y))),
                Brake = brake
            };
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Tick);

            sbyte x = 0, y = 0;
            if (serializer.IsWriter)
            {
                x = Quantize(Move.x);
                y = Quantize(Move.y);
            }

            serializer.SerializeValue(ref x);
            serializer.SerializeValue(ref y);
            serializer.SerializeValue(ref Brake);

            if (serializer.IsReader)
            {
                Move = new Vector2(Dequantize(x), Dequantize(y));
            }
        }

        static sbyte Quantize(float axis) => (sbyte)Mathf.RoundToInt(Mathf.Clamp(axis, -1f, 1f) * AxisScale);
        static float Dequantize(sbyte value) => value / AxisScale;

        public bool Equals(KartInput other) => Tick == other.Tick && Move == other.Move && Brake == other.Brake;
        public override bool Equals(object obj) => obj is KartInput other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Tick, Move, Brake);
    }

    /// <summary>
    /// The last few inputs, sent together every tick. If a packet is lost the next one
    /// still carries the missing inputs, so the server rarely has to guess.
    /// </summary>
    public struct KartInputBatch : INetworkSerializable
    {
        public const int MaxInputs = 8;

        public KartInput[] Inputs;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            int count = Inputs?.Length ?? 0;
            serializer.SerializeValue(ref count);

            if (serializer.IsReader)
            {
                count = Mathf.Clamp(count, 0, MaxInputs);
                Inputs = new KartInput[count];
            }

            for (int i = 0; i < count; i++)
            {
                Inputs[i].NetworkSerialize(serializer);
            }
        }
    }
}
