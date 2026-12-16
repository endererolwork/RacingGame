using System;
using UnityEngine;

namespace Race
{
    [Serializable]
    public class AxleInfo
    {
        public WheelCollider leftWheel;
        public WheelCollider rightWheel;
        public bool motor;
        public bool steering;
        [NonSerialized] public WheelFrictionCurve originalForwardFriction;
        [NonSerialized] public WheelFrictionCurve originalSidewaysFriction;
    }

    /// <summary>
    /// Tuning values for <see cref="KartMotor"/>.
    /// </summary>
    public struct KartMotorSettings
    {
        public float MaxMotorTorque;
        public float MaxSpeed;
        public float AccelerationResponse;
        public float MaxSteeringAngle;
        public AnimationCurve TurnCurve;
        public float TurnStrength;
        public float DriftSteeringMultiplier;
        public float DriftStiffness;
        public float BrakeTorque;
        public float BrakeDeceleration;
        public float DownForce;
        public float AirGravity;
        public float LateralGScale;
        public float MaxBankAngle;
        public float BankSpeed;
        public float CenterOfMassShift;
        public float CenterOfMassShiftSpeed;
    }

    /// <summary>
    /// Arcade driving model. It only reads the input it is given and the rigidbody state,
    /// and keeps no hidden timers, so the same input on the same state gives the same
    /// forces. That is what makes client prediction and replay possible.
    /// It does not step physics itself: the caller does that.
    /// </summary>
    public sealed class KartMotor
    {
        const float InputSnap = 0.7f;

        readonly KartMotorSettings settings;
        readonly Rigidbody rb;
        readonly Transform transform;
        readonly AxleInfo[] axles;
        readonly Vector3 baseCenterOfMass;

        public bool IsGrounded { get; private set; } = true;
        public Vector3 LocalVelocity => transform.InverseTransformDirection(rb.velocity);
        public float MaxSpeed => settings.MaxSpeed;

        public KartMotor(KartMotorSettings settings, Rigidbody rb, AxleInfo[] axles, Vector3 centerOfMass)
        {
            this.settings = settings;
            this.rb = rb;
            this.axles = axles;
            transform = rb.transform;
            baseCenterOfMass = centerOfMass;
            rb.centerOfMass = centerOfMass;

            foreach (AxleInfo axle in axles)
            {
                axle.originalForwardFriction = axle.leftWheel.forwardFriction;
                axle.originalSidewaysFriction = axle.leftWheel.sidewaysFriction;
            }
        }

        /// <summary>Applies one tick of input as forces and wheel settings.</summary>
        public void Simulate(in KartInput input, float deltaTime)
        {
            float throttle = SnapInput(input.Move.y);
            float steer = SnapInput(input.Move.x);

            IsGrounded = CheckGrounded();

            foreach (AxleInfo axle in axles)
            {
                ApplySteering(axle, steer * settings.MaxSteeringAngle, input.Brake);
                ApplyMotor(axle, throttle * settings.MaxMotorTorque);
                ApplyBrakeAndDrift(axle, input.Brake);
            }

            if (IsGrounded)
            {
                SimulateGrounded(throttle, steer, input.Brake, deltaTime);
            }
            else
            {
                rb.AddForce(Vector3.up * settings.AirGravity, ForceMode.Acceleration);
            }

            ApplyBanking(steer, deltaTime);
        }

        /// <summary>Moves wheel meshes to their colliders. Call once per rendered frame.</summary>
        public void UpdateWheelVisuals()
        {
            foreach (AxleInfo axle in axles)
            {
                UpdateWheelVisual(axle.leftWheel);
                UpdateWheelVisual(axle.rightWheel);
            }
        }

        void SimulateGrounded(float throttle, float steer, bool brake, float deltaTime)
        {
            Vector3 localVelocity = LocalVelocity;
            float speed = rb.velocity.magnitude;

            // Turning
            if (Mathf.Abs(throttle) > 0.1f || Mathf.Abs(localVelocity.z) > 1f)
            {
                float turnMultiplier = Mathf.Clamp01(settings.TurnCurve.Evaluate(speed / settings.MaxSpeed));
                float direction = localVelocity.z >= 0f ? 1f : -1f;
                rb.AddTorque(Vector3.up * (steer * direction * settings.TurnStrength * 100f * turnMultiplier));
            }

            // Acceleration: pull the horizontal velocity towards the target speed, keep vertical velocity
            if (brake)
            {
                localVelocity.z *= Mathf.Exp(-settings.BrakeDeceleration * deltaTime);
                rb.velocity = transform.TransformDirection(localVelocity);
            }
            else
            {
                Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
                Vector3 horizontal = Vector3.ProjectOnPlane(rb.velocity, Vector3.up);
                Vector3 target = forward * (throttle * settings.MaxSpeed);
                float blend = 1f - Mathf.Exp(-settings.AccelerationResponse * deltaTime);
                rb.velocity = Vector3.Lerp(horizontal, target, blend) + Vector3.up * rb.velocity.y;
            }

            // Downforce, stronger when sliding sideways
            float speedFactor = Mathf.Clamp01(speed / settings.MaxSpeed);
            float lateralG = Mathf.Abs(Vector3.Dot(rb.velocity, transform.right));
            float downForceFactor = Mathf.Max(speedFactor, lateralG / settings.LateralGScale);
            rb.AddForce(-transform.up * (settings.DownForce * rb.mass * downForceFactor));

            // Shift the centre of mass forward/back under throttle for weight transfer
            Vector3 shift = speed > 10f && Mathf.Abs(throttle) > 0.1f
                ? new Vector3(0f, 0f, Mathf.Sign(throttle) * settings.CenterOfMassShift)
                : Vector3.zero;
            rb.centerOfMass = Vector3.MoveTowards(rb.centerOfMass, baseCenterOfMass + shift,
                settings.CenterOfMassShiftSpeed * deltaTime);
        }

        void ApplyBanking(float steer, float deltaTime)
        {
            Vector3 euler = rb.rotation.eulerAngles;
            float targetBank = steer * -settings.MaxBankAngle;
            euler.z = Mathf.LerpAngle(euler.z, targetBank, deltaTime * settings.BankSpeed);
            rb.MoveRotation(Quaternion.Euler(euler));
        }

        void ApplySteering(AxleInfo axle, float steerAngle, bool brake)
        {
            if (!axle.steering) return;

            float angle = steerAngle * (brake ? settings.DriftSteeringMultiplier : 1f);
            axle.leftWheel.steerAngle = angle;
            axle.rightWheel.steerAngle = angle;
        }

        static void ApplyMotor(AxleInfo axle, float torque)
        {
            if (!axle.motor) return;

            axle.leftWheel.motorTorque = torque;
            axle.rightWheel.motorTorque = torque;
        }

        void ApplyBrakeAndDrift(AxleInfo axle, bool brake)
        {
            if (!axle.motor) return;

            // Stop the kart from tipping forward while drifting
            rb.constraints = brake ? RigidbodyConstraints.FreezeRotationX : RigidbodyConstraints.None;

            float brakeTorque = brake ? settings.BrakeTorque : 0f;
            axle.leftWheel.brakeTorque = brakeTorque;
            axle.rightWheel.brakeTorque = brakeTorque;

            SetFriction(axle.leftWheel, axle, brake);
            SetFriction(axle.rightWheel, axle, brake);
        }

        void SetFriction(WheelCollider wheel, AxleInfo axle, bool drifting)
        {
            WheelFrictionCurve forward = axle.originalForwardFriction;
            WheelFrictionCurve sideways = axle.originalSidewaysFriction;

            if (drifting)
            {
                forward.stiffness *= settings.DriftStiffness;
                sideways.stiffness *= settings.DriftStiffness;
            }

            wheel.forwardFriction = forward;
            wheel.sidewaysFriction = sideways;
        }

        bool CheckGrounded()
        {
            foreach (AxleInfo axle in axles)
            {
                if (axle.leftWheel.isGrounded || axle.rightWheel.isGrounded) return true;
            }

            return false;
        }

        static void UpdateWheelVisual(WheelCollider wheel)
        {
            if (wheel.transform.childCount == 0) return;

            wheel.GetWorldPose(out Vector3 position, out Quaternion rotation);
            wheel.transform.GetChild(0).SetPositionAndRotation(position, rotation);
        }

        static float SnapInput(float value) => value switch
        {
            >= InputSnap => 1f,
            <= -InputSnap => -1f,
            _ => value
        };
    }
}
