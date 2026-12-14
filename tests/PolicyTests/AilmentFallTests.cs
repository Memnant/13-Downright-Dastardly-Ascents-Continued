using dda;

internal static class AilmentFallTests
{
    internal static void Run(Action<bool, string> check)
    {
        check(AilmentFallPolicy.Chance(0.02f, 0.02f, 1) == 0, "threshold is per status and strict");
        check(AilmentFallPolicy.Chance(0.021f, 0, 1) > 0, "poison alone qualifies");
        check(AilmentFallPolicy.Chance(0, 0.021f, 1) > 0, "spores alone qualify");
        foreach (double dt in new[] { 0, -0.2, double.NaN })
            check(AilmentFallPolicy.Chance(1, 0, dt) == 0, "no roll without elapsed time");
        foreach (float total in new[] { 0.9999f, 1f, 1.1f })
            check(AilmentFallPolicy.Chance(total, 0, 1.0 / 240) == 1, "saturated roll");

        foreach (var (poison, spores) in new[] { (0.03125f, 0f), (0f, 0.5f), (0.375f, 0.125f), (0.625f, 0.25f) })
        {
            double prior = 1.0 / (2000 * (1.0 - poison - spores));
            check(Math.Abs(AilmentFallPolicy.Chance(poison, spores, 1.0 / 60) - prior) < 1e-12, "preserve 60 FPS baseline");
            double miss = Math.Pow(1 - prior, 600);
            foreach (int fps in new[] { 15, 30, 60, 90, 120, 144, 165, 240, 360 })
            {
                double perFrame = AilmentFallPolicy.Chance(poison, spores, 1.0 / fps);
                check(Math.Abs(Math.Pow(1 - perFrame, fps * 10) - miss) < 1e-11, $"10 s risk at {fps} FPS");
            }
            double mixed = 1;
            for (int i = 0; i < 200; i++)
                foreach (double dt in new[] { 0.005, 0.030, 0.015 })
                    mixed *= 1 - AilmentFallPolicy.Chance(poison, spores, dt);
            check(Math.Abs(mixed - miss) < 1e-11, "variable frame times preserve risk");
        }
    }
}
