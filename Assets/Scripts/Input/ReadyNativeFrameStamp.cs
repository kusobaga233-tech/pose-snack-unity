#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using YouDooSDK.Native;

namespace PoseSnake.Input
{
    // Runtime SDK's published skeleton sequence is incremented on each managed parse,
    // including rereads of the latest native frame. Use the vendor frame ID/timestamp
    // that belongs to the underlying frame instead. This is a read-only query.
    internal sealed class ReadyNativeFrameStamp : AndroidParseData
    {
        internal static long ReadLatest()
        {
            try
            {
                long pointer = GetLatestFrameInfoPtr();
                if (pointer == 0) return 0;
                long frameTimeMs, hardwareBuffer;
                int width, height, persons;
                GetFrameInfoBasicByType(pointer, (int)YouDooSDKConstants.DetectType.DETECT_TYPE_PERSON,
                    out frameTimeMs, out width, out height, out hardwareBuffer, out persons);
                return Math.Max(0L, frameTimeMs);
            }
            catch (Exception)
            {
                // Adapter/backend in teardown, unsupported device, etc. Never use its cached pose.
                return 0;
            }
        }
    }
}
#endif
