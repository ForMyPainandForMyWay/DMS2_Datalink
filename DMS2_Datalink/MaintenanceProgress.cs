using System;

namespace DMS2_Datalink;

// Pure game-time arithmetic, shared with the regression checks.
public static class MaintenanceProgress
{
    public const int TicksPerDay = 60000;
    public const int TicksPerHour = 2500;
    public const int DeploymentDuration = TicksPerHour;

    public static double Advance(double progress, int elapsedTicks, bool receivingMaintenance)
    {
        double rate = receivingMaintenance ? 1d / TicksPerDay : -0.1d / TicksPerHour;
        double next = progress + Math.Max(0, elapsedTicks) * rate;
        // Avoid leaving a full day just short of completion through roundoff.
        return next >= 1d - 1e-10 ? 1d : Math.Clamp(next, 0d, 1d);
    }
}
