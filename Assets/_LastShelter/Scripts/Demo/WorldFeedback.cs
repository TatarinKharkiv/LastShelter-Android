using System.Collections.Generic;
using UnityEngine;

namespace LastShelter
{
    // Ограниченный пул: эффекты не создают команды и не меняют коллизии.
    public sealed class WorldFeedback : MonoBehaviour
    {
        private sealed class Pulse { public LineRenderer line; public float start; public float radius; public Color color; }
        private readonly List<Pulse> pulses = new List<Pulse>();
        private Material material;
        private LineRenderer cargo, extraction;
        private bool cargoVisible, extractionVisible;
        public static WorldFeedback Create(Transform parent)
        {
            var obj = new GameObject("World feedback"); obj.transform.SetParent(parent, false);
            var feedback = obj.AddComponent<WorldFeedback>();
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            if (shader == null) { Destroy(obj); return null; }
            feedback.material = new Material(shader);
            for (int i = 0; i < 12; i++) feedback.pulses.Add(new Pulse { line = feedback.Ring("Pulse", .055f) });
            feedback.cargo = feedback.Ring("Cargo beacon", .09f);
            feedback.extraction = feedback.Ring("Extraction beacon", .11f);
            return feedback;
        }
        private LineRenderer Ring(string name, float width)
        {
            var obj = new GameObject(name); obj.transform.SetParent(transform, false);
            var line = obj.AddComponent<LineRenderer>(); line.sharedMaterial = material; line.useWorldSpace = true;
            line.loop = true; line.positionCount = 32; line.widthMultiplier = width;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; line.receiveShadows = false; line.enabled = false;
            return line;
        }
        public void Emit(Vector3 position, Color color, float radius = 1)
        {
            Pulse chosen = pulses[0];
            foreach (var pulse in pulses) { if (!pulse.line.enabled) { chosen = pulse; break; } if (pulse.start < chosen.start) chosen = pulse; }
            chosen.start = Time.unscaledTime; chosen.radius = radius; chosen.color = color;
            chosen.line.transform.position = position; chosen.line.enabled = true;
        }
        public void SetRaid(bool active, bool checkpoint)
        { extractionVisible = active; cargoVisible = active && !checkpoint; }
        private static void Draw(LineRenderer line, Vector3 center, float radius, Color color)
        {
            line.startColor = line.endColor = color;
            for (int i = 0; i < 32; i++) { float a = i * Mathf.PI * 2 / 32; line.SetPosition(i, center + new Vector3(Mathf.Cos(a) * radius, .12f, Mathf.Sin(a) * radius)); }
        }
        private void Update()
        {
            foreach (var pulse in pulses)
            {
                if (!pulse.line.enabled) continue;
                float t = (Time.unscaledTime - pulse.start) / .55f;
                if (t >= 1) { pulse.line.enabled = false; continue; }
                Draw(pulse.line, pulse.line.transform.position, pulse.radius * (.25f + t), Color.Lerp(pulse.color, Color.black, t));
            }
            float beat = Mathf.Sin(Time.unscaledTime * 3) * .1f;
            cargo.enabled = cargoVisible; extraction.enabled = extractionVisible;
            if (cargoVisible) Draw(cargo, new Vector3(23, 0, -12), 1.3f + beat, new Color(1, .75f, .18f));
            if (extractionVisible) Draw(extraction, new Vector3(18, 0, -20), 2.3f + beat, new Color(.25f, 1, .55f));
        }
        private void OnDestroy() { if (material != null) Destroy(material); }
    }
}
