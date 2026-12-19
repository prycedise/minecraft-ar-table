using System;
using ArTable.Core.Protocol;

namespace ArTable.Core.World
{
    /// <summary>
    /// Smooths one player figure between <c>entities</c> updates (about 10 a second) so it glides instead of
    /// jumping, and keeps a walk cycle going while it moves. Works in world coordinates; no Unity types.
    /// </summary>
    public sealed class FigureMotion
    {
        /// <summary>Further than this (blocks) from the target and the figure jumps there (teleport, respawn).</summary>
        public const double SnapDistance = 4;
        /// <summary>How fast the figure closes the gap, per second. 15 settles within about 0.2 s.</summary>
        public const double Rate = 15;
        /// <summary>Walk cycle radians per block walked: one stride (two steps) every 1.6 blocks or so.</summary>
        public const double StrideRadians = 4;

        public double X { get; private set; }
        public double Y { get; private set; }
        public double Z { get; private set; }
        public float Yaw { get; private set; }
        public float HeadYaw { get; private set; }
        public float Pitch { get; private set; }
        /// <summary>0 standing, 1 fully crouched; eased.</summary>
        public float Crouch { get; private set; }
        /// <summary>Walk cycle phase in radians.</summary>
        public double WalkPhase { get; private set; }
        /// <summary>0 standing still, up to 1 walking; how far the limbs swing.</summary>
        public float WalkAmount { get; private set; }

        private bool _placed;

        /// <summary>Moves towards <paramref name="target"/> over <paramref name="dt"/> seconds.</summary>
        public void Step(PlayerInfo target, double dt) =>
            Step(target.X, target.Y, target.Z, target.Yaw, target.HeadYaw, target.Pitch, target.Sneaking, dt);

        /// <summary>Moves towards another entity's latest position and angles over <paramref name="dt"/> seconds.</summary>
        public void Step(MobInfo target, double dt) =>
            Step(target.X, target.Y, target.Z, target.Yaw, target.HeadYaw, target.Pitch, false, dt);

        private void Step(double tx, double ty, double tz, float yaw, float headYaw, float pitch, bool sneaking, double dt)
        {
            var target = (X: tx, Y: ty, Z: tz, Yaw: yaw, HeadYaw: headYaw, Pitch: pitch, Sneaking: sneaking);
            double dx = target.X - X, dy = target.Y - Y, dz = target.Z - Z;
            if (!_placed || dx * dx + dy * dy + dz * dz > SnapDistance * SnapDistance)
            {
                _placed = true;
                X = target.X;
                Y = target.Y;
                Z = target.Z;
                Yaw = target.Yaw;
                HeadYaw = target.HeadYaw;
                Pitch = target.Pitch;
                Crouch = target.Sneaking ? 1 : 0;
                WalkAmount = 0;
                return;
            }
            double k = 1 - Math.Exp(-Rate * Math.Max(0, dt));
            double mx = dx * k, mz = dz * k;
            X += mx;
            Y += dy * k;
            Z += dz * k;
            Yaw = LerpAngle(Yaw, target.Yaw, k);
            HeadYaw = LerpAngle(HeadYaw, target.HeadYaw, k);
            Pitch = (float)(Pitch + (target.Pitch - Pitch) * k);
            Crouch = (float)(Crouch + ((target.Sneaking ? 1 : 0) - Crouch) * k);

            double walked = Math.Sqrt(mx * mx + mz * mz);
            WalkPhase = (WalkPhase + walked * StrideRadians) % (2 * Math.PI);
            // walking speed is about 4.3 blocks/s; full swing from about 2 blocks/s
            double speed = dt > 1e-6 ? walked / dt : 0;
            float wanted = (float)Math.Min(1, speed / 2);
            WalkAmount = (float)(WalkAmount + (wanted - WalkAmount) * (1 - Math.Exp(-10 * Math.Max(0, dt))));
        }

        /// <summary>Moves <paramref name="from"/> towards <paramref name="to"/> the short way round.</summary>
        public static float LerpAngle(float from, float to, double t)
        {
            double delta = ((to - from) % 360 + 540) % 360 - 180;
            return (float)(from + delta * t);
        }
    }
}
