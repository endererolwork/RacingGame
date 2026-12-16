using System;
using UnityEngine;
using Utilities;

namespace Race
{
    public class AIInput : MonoBehaviour, ITickedDrive
    {
        public Circuit circuit;
        public AIDriverData driverData;
        public Vector2 Move { get; private set; }
        public bool IsBraking { get; private set; }

        private int currentWaypointIndex;
        private int currentCornerIndex;

        private CountdownTimer driftTimer;

        private float previousYaw; // The yaw of the kart in the previous frame.

        // Stuck recovery. Speed alone misses a kart that shakes against a wall, so look at
        // how far it really got over a time window instead.
        const float StuckWindow = 2f;        // seconds per check
        const float StuckDistance = 4f;      // metres it must cover in one window
        const float ReverseTime = 1.5f;      // seconds of reversing per attempt
        const int AttemptsBeforeReset = 2;   // failed reverse attempts before jumping back to the track
        private Vector3 windowStartPosition;
        private float windowTimer;
        private float reverseTimer;
        private int failedAttempts;
        private float reverseSteer;
        private Rigidbody body;

        // Progress check: catches karts that keep moving but never reach the next waypoint
        // (for example circling off the track after a jump).
        const float MaxTimeWithoutProgress = 10f;
        private float timeSinceWaypoint;
        private int lastWaypointIndex;

        public void AddDriverData(AIDriverData data) => driverData = data;
        public void AddCircuit(Circuit circuit) => this.circuit = circuit;

        private void Start()
        {
            if (circuit == null || driverData == null)
            {
                throw new InvalidOperationException("AIInput needs a circuit and driver data before Start.");
            }

            previousYaw = transform.eulerAngles.y;
            windowStartPosition = transform.position;
            body = GetComponent<Rigidbody>();
            driftTimer = new CountdownTimer(driverData.timeToDrift);
            driftTimer.OnTimerStart += () => IsBraking = true;
            driftTimer.OnTimerStop += () => IsBraking = false;



        }

        // Called by the kart right before each simulation tick, so the AI decides at the
        // same rate the kart moves (and only on the machine that simulates it).
        public void OnSimulationTick(float deltaTime)
        {
            if (driftTimer == null) return; // Start has not run yet

            driftTimer.Tick(deltaTime);
            if (CheckProgress(deltaTime)) return;
            if (HandleStuck(deltaTime)) return;
            if (circuit.waypoints.Length == 0)
            {
                return;
            }

            float currentYaw = transform.eulerAngles.y;  // Calculate angular velocity
            float deltaYaw = Mathf.DeltaAngle(previousYaw, currentYaw); // Make sure the values are in the right order.
            float angularVelocity = deltaYaw / deltaTime;
            previousYaw = currentYaw;

            Vector3 toNextPoint = circuit.waypoints[currentWaypointIndex].position - transform.position;
            Vector3 toNextCorner = circuit.waypoints[currentCornerIndex].position - transform.position;
            var distanceToNextPoint = toNextPoint.magnitude;
            var distanceToNextCorner = toNextCorner.magnitude;
            
            // IF the kart comes within range of the next waypoint, move to the next waypoint.
            if (distanceToNextPoint < driverData.proximityThreshold)
            {
                currentWaypointIndex = (currentWaypointIndex + 1) % circuit.waypoints.Length;
            }
            // IF the kart comes within range of the next corner, update to the corner waypoint.
            if (distanceToNextCorner < driverData.updateCornerRange)
            {
                currentCornerIndex = currentWaypointIndex;
            }
            
            //Drift Logic
            if (distanceToNextCorner < driverData.brakeRange && !driftTimer.IsRunning)
            {
                driftTimer.Start();
            }
            //Adjust speed
            Move = Move.With(y: driftTimer.IsRunning ? driverData.speedWhileDrifting : 1f);
            
            //Adjust Turning
            Vector3 desiredForward = toNextPoint.normalized;
            Vector3 currentForward = transform.forward;
            float turnAngle = Vector3.SignedAngle(currentForward, desiredForward, Vector3.up);
            
            // Updates Move based on the value of turnAngle
            Move = turnAngle switch
            {
                > 5f => Move.With(x: 1f),
                < -5f => Move.With(x: -1f),
                _ => Move.With(x: 0f)
            };

            //Counter-steer logic
            if (Mathf.Abs(angularVelocity) > driverData.spinThreshold)
            {
                Move = Move.With(x: -Mathf.Sign(angularVelocity));
                IsBraking = true;
            }
            else
            {
                IsBraking = false;
            }

        }
    
        /// <summary>Returns true while the AI is recovering from being stuck.</summary>
        bool HandleStuck(float deltaTime)
        {
            if (reverseTimer > 0f)
            {
                reverseTimer -= deltaTime;
                Move = new Vector2(reverseSteer, -1f);
                IsBraking = false;
                if (reverseTimer <= 0f) StartWindow();
                return true;
            }

            windowTimer += deltaTime;
            if (windowTimer < StuckWindow) return false;

            bool moved = (transform.position - windowStartPosition).sqrMagnitude > StuckDistance * StuckDistance;
            StartWindow();

            if (moved)
            {
                failedAttempts = 0;
                return false;
            }

            failedAttempts++;
            if (failedAttempts > AttemptsBeforeReset)
            {
                ResetToTrack();
                return false;
            }

            // Reverse with the wheels turned away from the next waypoint, so the nose swings
            // towards it. Alternate the side on each attempt in case the first one hits a wall too.
            Vector3 toNext = circuit.waypoints[currentWaypointIndex].position - transform.position;
            float turn = Vector3.SignedAngle(transform.forward, toNext, Vector3.up);
            reverseSteer = (turn > 0f ? -1f : 1f) * (failedAttempts % 2 == 1 ? 1f : -1f);
            reverseTimer = ReverseTime;
            return true;
        }

        bool CheckProgress(float deltaTime)
        {
            if (currentWaypointIndex != lastWaypointIndex)
            {
                lastWaypointIndex = currentWaypointIndex;
                timeSinceWaypoint = 0f;
                return false;
            }

            timeSinceWaypoint += deltaTime;
            if (timeSinceWaypoint < MaxTimeWithoutProgress) return false;

            ResetToTrack();
            return true;
        }

        void StartWindow()
        {
            windowTimer = 0f;
            windowStartPosition = transform.position;
        }

        /// <summary>Last resort: put the kart on the previous waypoint, facing the next one.</summary>
        void ResetToTrack()
        {
            failedAttempts = 0;
            timeSinceWaypoint = 0f;

            // Only the machine that simulates the kart may move it; elsewhere the server
            // would pull it back anyway.
            var networkObject = GetComponent<Unity.Netcode.NetworkObject>();
            if (networkObject != null && networkObject.IsSpawned && !networkObject.NetworkManager.IsServer) return;

            int count = circuit.waypoints.Length;
            Vector3 from = circuit.waypoints[(currentWaypointIndex - 1 + count) % count].position;
            Vector3 to = circuit.waypoints[currentWaypointIndex].position;
            Vector3 direction = Vector3.ProjectOnPlane(to - from, Vector3.up);
            Quaternion rotation = direction.sqrMagnitude > 0.01f ? Quaternion.LookRotation(direction) : transform.rotation;

            if (body != null)
            {
                new KartState
                {
                    Position = from + Vector3.up,
                    Rotation = rotation,
                    Velocity = Vector3.zero,
                    AngularVelocity = Vector3.zero
                }.ApplyTo(body);
            }

            previousYaw = rotation.eulerAngles.y;
            StartWindow();
        }
    }
}