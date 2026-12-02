using System;

namespace ProgressionIntegration
{
    public static class RefineryDose
    {
        public static int Request(int required, double available, double eligible)
        {
            var cap = Math.Min(required, Math.Min(available, eligible));
            return double.IsFinite(cap) && cap >= 1 ? (int)Math.Floor(cap) : 0;
        }
    }
}
