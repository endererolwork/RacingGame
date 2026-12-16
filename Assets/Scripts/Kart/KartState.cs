using Unity.Netcode;
using UnityEngine;

namespace Race
{
    /// <summary>
    /// Physics state of a kart at the end of a tick.
    /// </summary>
    public struct KartState : INetworkSerializable
    {
        public int Tick;
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 Velocity;
        public Vector3 AngularVelocity;

        public static KartState Capture(int tick, Rigidbody rb)
        {
            return new KartState
            {
                Tick = tick,
                Position = rb.position,
                Rotation = rb.rotation,
                Velocity = rb.velocity,
                AngularVelocity = rb.angularVelocity
            };
        }

        public void ApplyTo(Rigidbody rb)
        {
            rb.position = Position;
            rb.rotation = Rotation;
            rb.transform.SetPositionAndRotation(Position, Rotation);

            if (!rb.isKinematic)
            {
                rb.velocity = Velocity;
                rb.angularVelocity = AngularVelocity;
            }
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Tick);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Rotation);
            serializer.SerializeValue(ref Velocity);
            serializer.SerializeValue(ref AngularVelocity);
        }
    }
}
