using Cinemachine;
using Unity.Netcode;
using UnityEngine;

namespace Race
{
    /// <summary>
    /// The kart component. It holds the tuning values and wires the parts together:
    /// <list type="bullet">
    /// <item><see cref="KartMotor"/> - driving physics</item>
    /// <item><see cref="ClientPrediction"/> - local player prediction and reconciliation</item>
    /// <item><see cref="ServerInputBuffer"/> - server side input queue for client karts</item>
    /// <item><see cref="SnapshotInterpolator"/> - smooth movement for everyone else's karts</item>
    /// </list>
    /// Networking model: the server is the authority. The owning client predicts its own
    /// kart, the server simulates every kart with the inputs it receives and sends states
    /// back, and other clients see interpolated snapshots.
    /// Works offline too (no NetworkManager): then it simply drives in FixedUpdate.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class CarController : NetworkBehaviour, ISimulatedKart
    {
        [Header("Axle Information")]
        [SerializeField] AxleInfo[] axleInfos;

        [Header("Motor Attributes")]
        [SerializeField] float maxMotorTorque = 3000f;
        [SerializeField] float maxSpeed = 60f;
        [Tooltip("How quickly the kart reaches the target speed (1/s).")]
        [SerializeField] float accelerationResponse = 1f;

        [Header("Steering Attributes")]
        [SerializeField] float maxSteeringAngle = 30f;
        [SerializeField] AnimationCurve turnCurve = AnimationCurve.Linear(0f, 1f, 1f, 0.5f);
        [SerializeField] float turnStrength = 1500f;

        [Header("Braking and Drifting Attributes")]
        [SerializeField] float driftSteeringMultiplier = 1.5f;
        [Tooltip("Wheel friction multiplier while drifting.")]
        [SerializeField, Range(0.1f, 1f)] float driftStiffness = 0.5f;
        [SerializeField] float brakeTorque = 10000f;
        [Tooltip("How quickly forward speed drops while braking (1/s).")]
        [SerializeField] float brakeDeceleration = 1.5f;

        [Header("Physics")]
        [SerializeField] Transform centerOfMass;
        [SerializeField] float downForce = 100f;
        [Tooltip("Extra vertical acceleration while airborne (negative = down).")]
        [SerializeField] float gravity = -9.81f;
        [SerializeField] float lateralGScale = 10f;
        [SerializeField] float centerOfMassShift = -0.5f;
        [SerializeField] float centerOfMassShiftSpeed = 2f;

        [Header("Banking")]
        [SerializeField] float maxBankAngle = 5f;
        [SerializeField] float bankSpeed = 2f;

        [Header("References")]
        [SerializeField] InputReader playerInput;
        [SerializeField] CinemachineVirtualCamera playerCamera;
        [SerializeField] AudioListener playerAudioListener;

        [Header("Recovery")]
        [Tooltip("Put the kart back on the track if it falls this far below the last place it was grounded (m).")]
        [SerializeField] float fallResetDistance = 25f;

        [Header("Netcode")]
        [Tooltip("Allowed difference between predicted and server position before a correction (m).")]
        [SerializeField] float reconciliationThreshold = 0.25f;
        [Tooltip("Allowed difference between predicted and server rotation before a correction (deg).")]
        [SerializeField] float reconciliationAngleThreshold = 5f;
        [Tooltip("How far in the past other karts are drawn, so there is always a snapshot to blend to (s).")]
        [SerializeField] float interpolationDelay = 0.1f;
        [SerializeField] float maxExtrapolation = 0.25f;
        [Tooltip("Send a state every N ticks.")]
        [SerializeField, Min(1)] int stateSendInterval = 1;
        [SerializeField, Range(1, KartInputBatch.MaxInputs)] int redundantInputs = 4;
        [SerializeField] int maxReplayTicks = 120;

        [Header("Netcode Debug")]
        [Tooltip("Shows a cube at the last server position of this kart.")]
        [SerializeField] bool showNetworkDebug;
        [SerializeField] GameObject serverCube;
        [SerializeField] GameObject clientCube;

        Rigidbody rb;
        KartMotor motor;
        IDrive input;

        ClientPrediction prediction;
        ServerInputBuffer serverInputs;
        SnapshotInterpolator interpolator;
        KartInput[] inputBatch;
        bool hasNewServerInput;

        Vector3 lastSafePosition;
        Quaternion lastSafeRotation;
        float safePoseTimer;

        public bool IsGrounded => motor == null || motor.IsGrounded;
        public Vector3 Velocity => motor?.LocalVelocity ?? Vector3.zero;
        public float MaxSpeed => maxSpeed;
        public int Corrections => prediction?.Corrections ?? 0;

        bool IsNetworked => IsSpawned;
        bool IsPredictedLocally => IsOwner && !IsServer;
        bool IsSimulatedHere => IsServer || IsOwner;

        void Awake()
        {
            rb = GetComponent<Rigidbody>();
            motor = new KartMotor(BuildSettings(), rb, axleInfos,
                centerOfMass != null ? centerOfMass.localPosition : rb.centerOfMass);

            if (input == null && playerInput != null) input = playerInput;

            // Fast karts on thin track colliders need continuous collision detection.
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            lastSafePosition = rb.position;
            lastSafeRotation = rb.rotation;

            if (serverCube) serverCube.SetActive(false);
            if (clientCube) clientCube.SetActive(false);
        }

        /// <summary>Lets a spawner give this kart another driver (for example an AI).</summary>
        public void SetInput(IDrive driver) => input = driver;

        KartMotorSettings BuildSettings() => new()
        {
            MaxMotorTorque = maxMotorTorque,
            MaxSpeed = maxSpeed,
            AccelerationResponse = accelerationResponse,
            MaxSteeringAngle = maxSteeringAngle,
            TurnCurve = turnCurve,
            TurnStrength = turnStrength,
            DriftSteeringMultiplier = driftSteeringMultiplier,
            DriftStiffness = driftStiffness,
            BrakeTorque = brakeTorque,
            BrakeDeceleration = brakeDeceleration,
            DownForce = downForce,
            AirGravity = gravity,
            LateralGScale = lateralGScale,
            MaxBankAngle = maxBankAngle,
            BankSpeed = bankSpeed,
            CenterOfMassShift = centerOfMassShift,
            CenterOfMassShiftSpeed = centerOfMassShiftSpeed,
        };

        #region Network lifecycle

        public override void OnNetworkSpawn()
        {
            bool isLocalPlayer = IsLocalPlayer;
            // AI prefabs may not have a camera or listener assigned
            if (playerCamera != null) playerCamera.Priority = isLocalPlayer ? 100 : 0;
            if (playerAudioListener != null) playerAudioListener.enabled = isLocalPlayer;

            if (isLocalPlayer && input is IInputToggle toggle) toggle.Enable();

            if (IsPredictedLocally)
            {
                prediction = new ClientPrediction
                {
                    PositionTolerance = reconciliationThreshold,
                    RotationTolerance = reconciliationAngleThreshold
                };
                inputBatch = new KartInput[redundantInputs];
            }

            if (IsServer && !IsOwner)
            {
                serverInputs = new ServerInputBuffer();
            }

            if (!IsSimulatedHere)
            {
                // Someone else's kart: positions come from snapshots, physics must not move it.
                interpolator = new SnapshotInterpolator();
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                rb.isKinematic = true;
                rb.interpolation = RigidbodyInterpolation.None;
            }

            if (showNetworkDebug && IsOwner && serverCube) serverCube.SetActive(true);

            KartSimulation.Register(this, NetworkManager);
        }

        public override void OnNetworkDespawn()
        {
            KartSimulation.Unregister(this);
            if (IsLocalPlayer && input is IInputToggle toggle) toggle.Disable();
        }

        public override void OnDestroy()
        {
            KartSimulation.Unregister(this);
            base.OnDestroy();
        }

        #endregion

        #region Simulation (called by KartSimulation on every tick)

        void ISimulatedKart.Reconcile(int tick, float deltaTime)
        {
            if (!IsPredictedLocally) return;
            if (!prediction.NeedsCorrection(out KartState serverState)) return;

            // Rewind to what the server says, then replay every input we sent after it.
            serverState.ApplyTo(rb);
            prediction.RecordState(serverState);

            int firstTick = Mathf.Max(serverState.Tick + 1, tick - maxReplayTicks);
            for (int replayTick = firstTick; replayTick < tick; replayTick++)
            {
                if (!prediction.TryGetInput(replayTick, out KartInput replayInput)) continue;

                motor.Simulate(replayInput, deltaTime);
                KartSimulation.StepPhysics();
                prediction.RecordState(KartState.Capture(replayTick, rb));
            }
        }

        void ISimulatedKart.ApplyInput(int tick, float deltaTime)
        {
            if (!IsSimulatedHere) return;

            KartInput tickInput;
            if (IsOwner)
            {
                tickInput = SampleInput(tick, deltaTime);

                if (IsPredictedLocally)
                {
                    prediction.RecordInput(tickInput);
                    SendInputs();
                }
            }
            else
            {
                // Server simulating a client's kart
                tickInput = serverInputs.Next(out hasNewServerInput);
            }

            motor.Simulate(tickInput, deltaTime);
            if (IsServer) RecoverIfFallen(deltaTime);
        }

        void ISimulatedKart.AfterPhysicsStep(int tick)
        {
            if (IsPredictedLocally)
            {
                prediction.RecordState(KartState.Capture(tick, rb));
                return;
            }

            if (!IsServer || tick % stateSendInterval != 0) return;

            // Clients compare against the input tick, so only send a state that matches one.
            int stateTick = IsOwner ? tick : serverInputs.LastProcessedTick;
            bool ownerNeedsState = !IsOwner && hasNewServerInput;
            StateClientRpc(tick, ownerNeedsState, KartState.Capture(stateTick, rb));
        }

        KartInput SampleInput(int tick, float deltaTime)
        {
            if (input is ITickedDrive ticked) ticked.OnSimulationTick(deltaTime);

            return input != null
                ? KartInput.Create(tick, input.Move, input.IsBraking)
                : new KartInput { Tick = tick };
        }

        void SendInputs()
        {
            int count = prediction.CopyRecentInputs(inputBatch);
            var batch = new KartInputBatch { Inputs = new KartInput[count] };
            System.Array.Copy(inputBatch, batch.Inputs, count);
            InputServerRpc(batch);
        }

        #endregion

        #region RPCs

        [ServerRpc(Delivery = RpcDelivery.Unreliable)]
        void InputServerRpc(KartInputBatch batch)
        {
            // RequireOwnership is on by default, so only the owner can drive this kart.
            serverInputs?.Receive(batch.Inputs);
        }

        [ClientRpc(Delivery = RpcDelivery.Unreliable)]
        void StateClientRpc(int serverTick, bool forOwner, KartState state)
        {
            if (IsServer) return; // host already has the real state

            if (IsPredictedLocally)
            {
                if (forOwner) prediction.OnServerState(state);
                UpdateDebugCube(state.Position);
                return;
            }

            interpolator?.Add(serverTick * (double)KartSimulation.DeltaTime, state);
        }

        #endregion

        #region Frame update

        void FixedUpdate()
        {
            // Offline / single player: no network tick, use Unity's physics loop.
            if (IsNetworked) return;

            float dt = Time.fixedDeltaTime;
            KartInput offlineInput = SampleInput(0, dt);
            motor.Simulate(offlineInput, dt);
            RecoverIfFallen(dt);
        }

        /// <summary>
        /// Remembers where the kart last drove on solid ground and puts it back there if it
        /// falls through or off the track. Runs where the kart is authoritative (server or
        /// offline); the owning client is corrected by the normal reconciliation.
        /// </summary>
        void RecoverIfFallen(float deltaTime)
        {
            if (motor.IsGrounded)
            {
                safePoseTimer += deltaTime;
                if (safePoseTimer >= 1f)
                {
                    safePoseTimer = 0f;
                    lastSafePosition = rb.position;
                    lastSafeRotation = Quaternion.Euler(0f, rb.rotation.eulerAngles.y, 0f);
                }
                return;
            }

            if (rb.position.y > lastSafePosition.y - fallResetDistance) return;

            new KartState
            {
                Position = lastSafePosition + Vector3.up,
                Rotation = lastSafeRotation,
                Velocity = Vector3.zero,
                AngularVelocity = Vector3.zero
            }.ApplyTo(rb);
        }

        void Update()
        {
            if (IsNetworked && interpolator != null)
            {
                double renderTime = NetworkManager.ServerTime.Time - interpolationDelay;
                if (interpolator.TrySample(renderTime, maxExtrapolation, out Vector3 position, out Quaternion rotation))
                {
                    transform.SetPositionAndRotation(position, rotation);
                }
            }
        }

        void LateUpdate() => motor.UpdateWheelVisuals();

        void UpdateDebugCube(Vector3 serverPosition)
        {
            if (!showNetworkDebug || !serverCube) return;
            serverCube.transform.position = serverPosition + Vector3.up * 4f;
        }

        #endregion
    }
}
