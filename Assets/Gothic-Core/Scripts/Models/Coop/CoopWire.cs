using LiteNetLib.Utils;
using UnityEngine;

namespace Gothic.Core.Models.Coop
{
    /// <summary>
    /// Unity values in co-op messages.
    /// </summary>
    public static class CoopWire
    {
        public static void PutPosition(NetDataWriter writer, Vector3 position)
        {
            writer.Put(position.x);
            writer.Put(position.y);
            writer.Put(position.z);
        }

        public static Vector3 GetPosition(NetDataReader reader)
        {
            return new Vector3(reader.GetFloat(), reader.GetFloat(), reader.GetFloat());
        }

        public static void PutRotation(NetDataWriter writer, Quaternion rotation)
        {
            writer.Put(rotation.x);
            writer.Put(rotation.y);
            writer.Put(rotation.z);
            writer.Put(rotation.w);
        }

        public static Quaternion GetRotation(NetDataReader reader)
        {
            return new Quaternion(reader.GetFloat(), reader.GetFloat(), reader.GetFloat(), reader.GetFloat());
        }

        public static void PutPose(NetDataWriter writer, CoopAvatarPose pose)
        {
            PutPosition(writer, pose.HeadPosition);
            PutRotation(writer, pose.HeadRotation);
            PutPosition(writer, pose.LeftHandPosition);
            PutRotation(writer, pose.LeftHandRotation);
            PutPosition(writer, pose.RightHandPosition);
            PutRotation(writer, pose.RightHandRotation);
        }

        public static CoopAvatarPose GetPose(NetDataReader reader)
        {
            return new CoopAvatarPose
            {
                HeadPosition = GetPosition(reader),
                HeadRotation = GetRotation(reader),
                LeftHandPosition = GetPosition(reader),
                LeftHandRotation = GetRotation(reader),
                RightHandPosition = GetPosition(reader),
                RightHandRotation = GetRotation(reader)
            };
        }
    }
}
