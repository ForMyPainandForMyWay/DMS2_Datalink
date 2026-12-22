using UnityEngine;

namespace DMS2_Datalink;

internal static class DataLinkOverlayState
{
    private static int lastFrame = -9999;
    public static bool ShouldDraw => Time.frameCount <= lastFrame + 1;


    public static void Activate()
    {
        lastFrame = Time.frameCount;
    }


    public static bool IsVisible(CompDataNode node)
    {
        // 其他网络设施也要绘制
        return ShouldDraw && node != null && node.dataNet != null;
    }
}