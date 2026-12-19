using System;
using ArTable.Core.Protocol;

namespace ArTable.Core.World
{
    /// <summary>
    /// Converts between the miniature's mesh space and Minecraft world space. Mesh space is what
    /// <see cref="Meshing.GreedyMesher"/> outputs: block units relative to the region origin, with Z negated
    /// because Unity is left-handed: <c>mesh = (x - originX, y - originY, -(z - originZ))</c>.
    /// The caller turns device positions into mesh space with the miniature's transform (which holds the
    /// table anchor and scale), so this is the <c>regionOrigin + (devicePos - tableAnchor) / scale</c> step.
    /// </summary>
    public static class TableMapping
    {
        /// <summary>
        /// The device pose in world coordinates, from its position and forward direction in mesh space.
        /// </summary>
        public static DevicePose ToWorld(Region region, double mx, double my, double mz,
            double forwardX, double forwardY, double forwardZ, double headSize = 0)
        {
            double x = region.OriginX + mx;
            double y = region.OriginY + my;
            double z = region.OriginZ - mz;
            Look(forwardX, forwardY, -forwardZ, out float yaw, out float pitch);
            return new DevicePose(x, y, z, yaw, pitch, headSize);
        }

        /// <summary>
        /// Minecraft yaw and pitch for a direction in world space. Minecraft's look vector is
        /// <c>(-sin(yaw) cos(pitch), -sin(pitch), cos(yaw) cos(pitch))</c>; this inverts it.
        /// Looking straight up or down gives yaw 0.
        /// </summary>
        public static void Look(double dx, double dy, double dz, out float yaw, out float pitch)
        {
            double horizontal = Math.Sqrt(dx * dx + dz * dz);
            yaw = horizontal < 1e-9 ? 0f : (float)(Math.Atan2(-dx, dz) * 180.0 / Math.PI);
            pitch = (float)(-Math.Atan2(dy, horizontal) * 180.0 / Math.PI);
        }
    }
}
