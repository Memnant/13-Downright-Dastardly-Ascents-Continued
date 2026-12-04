using UnityEngine;

namespace dda;

// A Nadir route can lack a rain zone. These emitters follow the game's StormVisual
// so the observer, audio and photosensitivity options also apply on those maps.
internal static class NadirPrecipitation
{
    private static Material particleMaterial;
    private static Texture2D particleTexture;

    internal static WindChillZone CreateRain(Transform parent)
    {
        var root = new GameObject("Nadir Rain");
        root.SetActive(false);
        try
        {
            root.transform.SetParent(parent, false);
            var zone = root.AddComponent<WindChillZone>();
            zone.setSlippy = true;
            zone.statusApplicationPerSecond = 0;
            zone.windForce = 0;
            zone.lightVolumeSampleThreshold_lower = .08f;
            zone.lightVolumeSampleThreshold_margin = .15f;
            zone.windIntensityCurve = AnimationCurve.Linear(0, 1, 1, 1);

            var sphere = new GameObject("Rain");
            sphere.transform.SetParent(root.transform, false);
            sphere.tag = "Rain";
            var fog = sphere.AddComponent<FogConfig>();
            fog.zone = zone;
            fog.windTint = new Color(.65f, .72f, .8f);
            fog.windSkyBrightnessValue = .8f;
            fog.windTexture = Texture2D.grayTexture;
            fog.windSphereScale = 1;
            fog.windFogDensity = 7;
            fog.maxVal = .25f;
            fog.straightDown = true;
            var visual = sphere.AddComponent<StormVisual>();
            visual.stormType = StormVisual.StormType.Rain;
            visual.part = new[] { CreateDrops(sphere.transform) };
            visual.usePhotosensitiveMode = true;
            return zone;
        }
        catch { Object.Destroy(root); throw; }
    }

    private static ParticleSystem CreateDrops(Transform parent)
    {
        var drops = CreateEmitter(parent, "Raindrops", Vector3.up * 9f, new Vector3(18, .5f, 18), 800);
        var main = drops.main;
        main.startLifetime = 1f;
        main.startSize = .045f;
        main.startColor = new Color(.68f, .81f, .97f, .58f);
        var velocity = drops.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.y = -19f;
        var renderer = drops.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.lengthScale = 2;
        renderer.velocityScale = .02f;
        return drops;
    }

    internal static void AddBlowingSnow(WindChillZone zone)
    {
        var visual = zone.GetComponentInChildren<StormVisual>(true);
        var flakes = CreateEmitter(visual.transform, "Blowing snow", new Vector3(0, 2, -10),
            new Vector3(20, 14, 2), 1050);
        var main = flakes.main;
        main.startLifetime = 1.8f;
        main.maxParticles = 2000;
        main.startSize = new ParticleSystem.MinMaxCurve(.035f, .10f);
        main.startColor = new Color(.90f, .95f, 1f, .92f);
        var velocity = flakes.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.Local;
        velocity.z = 13f;
        velocity.y = -2.4f;
        var noise = flakes.noise;
        noise.enabled = true;
        noise.strength = .6f;
        noise.frequency = .45f;
        noise.quality = ParticleSystemNoiseQuality.Low;
        var renderer = flakes.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.lengthScale = 1.1f;
        renderer.velocityScale = .008f;
        // StormVisual points downwind and applies the game's photosensitivity setting to both layers.
        visual.part = new[] { visual.part[0], flakes };
    }

    private static ParticleSystem CreateEmitter(Transform parent, string name, Vector3 offset, Vector3 volume, float rate)
    {
        var emitter = new GameObject(name);
        emitter.transform.SetParent(parent, false);
        emitter.transform.localPosition = offset;
        var particles = emitter.AddComponent<ParticleSystem>();
        var main = particles.main;
        main.playOnAwake = false;
        main.startSpeed = 0;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var emission = particles.emission;
        emission.rateOverTime = rate;
        var shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = volume;
        if (particleMaterial == null)
        {
            var shader = Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default");
            if (shader == null) throw new System.InvalidOperationException("Precipitation particle shader is unavailable.");
            const int size = 16;
            particleTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var point = new Vector2(x + .5f - size / 2f, y + .5f - size / 2f);
                    pixels[y * size + x] = new Color(1, 1, 1, Mathf.SmoothStep(0, 1, (1 - point.magnitude / (size / 2f)) * 1.6f));
                }
            particleTexture.SetPixels(pixels);
            particleTexture.Apply(false, true);
            particleMaterial = new Material(shader) { name = "Continued precipitation", mainTexture = particleTexture };
        }
        particles.GetComponent<ParticleSystemRenderer>().sharedMaterial = particleMaterial;
        return particles;
    }

    internal static void Release()
    {
        if (particleMaterial != null) Object.Destroy(particleMaterial);
        if (particleTexture != null) Object.Destroy(particleTexture);
        particleMaterial = null;
        particleTexture = null;
    }
}
