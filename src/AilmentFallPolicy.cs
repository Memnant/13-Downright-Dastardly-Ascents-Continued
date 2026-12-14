using System;

namespace dda;

internal static class AilmentFallPolicy
{
    // Match the original roll at 60 FPS. Over multiple frames it is the
    // probability of *not* falling that multiplies across elapsed game time.
    internal static double Chance(float poison, float spores, double seconds)
    {
        if (!(seconds > 0) || !(poison > 0.02f || spores > 0.02f)) return 0;
        double range = 2000.0 * (1.0 - poison - spores);
        if (double.IsNaN(range)) return 0;
        if (range <= 1.0) return 1;
        return 1.0 - Math.Pow(1.0 - 1.0 / range, seconds * 60.0);
    }
}
