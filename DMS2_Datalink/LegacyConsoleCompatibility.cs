using RimWorld;

namespace DMS2_Datalink;

// 旧版独立数据链控制台已并入原版通讯台。保留旧类型名，
// 让旧存档里的 Building_DataLinkConsole / JobDriver_UseDataConsole 仍能正常反序列化。
public class Building_DataLinkConsole : Building_CommsConsole
{
}

public class JobDriver_UseDataConsole : JobDriver_UseCommsConsoleDataLink
{
}
