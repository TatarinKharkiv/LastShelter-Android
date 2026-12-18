using UnityEngine;

namespace LastShelter
{
    // Низкополигональный силуэт и простая походка без внешних моделей и Animator.
    public sealed class ProceduralActor : MonoBehaviour
    {
        private Transform leftLeg, rightLeg, leftArm, rightArm;
        private bool interpolate;
        private Vector3 target, previous;
        private float phase;
        private int health;
        private int maximumHealth = 60;
        private float hitUntil;
        public static void Create(GameObject root, Material body, Material dark, bool enemy, float size)
        {
            var actor = root.AddComponent<ProceduralActor>(); actor.interpolate = enemy;
            actor.target = actor.previous = root.transform.position;
            Part(root.transform, "Torso", new Vector3(0, 1.15f, 0) * size, new Vector3(.55f, .65f, .3f) * size, body);
            Part(root.transform, "Head", new Vector3(0, 1.72f, .025f) * size, Vector3.one * .32f * size, dark);
            actor.leftLeg = Limb(root.transform, "Left leg", new Vector3(-.17f, .85f, 0) * size, .7f * size, dark);
            actor.rightLeg = Limb(root.transform, "Right leg", new Vector3(.17f, .85f, 0) * size, .7f * size, dark);
            actor.leftArm = Limb(root.transform, "Left arm", new Vector3(-.4f, 1.42f, 0) * size, .55f * size, body);
            actor.rightArm = Limb(root.transform, "Right arm", new Vector3(.4f, 1.42f, 0) * size, .55f * size, body);
            if (!enemy) Part(root.transform, "Backpack", new Vector3(0, 1.2f, -.28f) * size, new Vector3(.48f, .52f, .22f) * size, dark);
        }
        private static void Part(Transform parent, string name, Vector3 position, Vector3 scale, Material material)
        {
            var obj = GameObject.CreatePrimitive(PrimitiveType.Cube); obj.name = name;
            obj.transform.SetParent(parent, false); obj.transform.localPosition = position; obj.transform.localScale = scale;
            obj.GetComponent<Renderer>().sharedMaterial = material; var collider = obj.GetComponent<Collider>(); collider.enabled = false; Destroy(collider);
        }
        private static Transform Limb(Transform root, string name, Vector3 position, float length, Material material)
        {
            var pivot = new GameObject(name).transform; pivot.SetParent(root, false); pivot.localPosition = position;
            Part(pivot, name + " mesh", Vector3.down * length * .5f, new Vector3(length * .24f, length, length * .27f), material);
            return pivot;
        }
        public void SetTarget(Vector3 position, int hp, int maximum = 60) { target = position; maximumHealth = maximum; if (health > 0 && hp < health) hitUntil = Time.unscaledTime + .2f; health = hp; }
        private void Update()
        {
            if (interpolate) transform.position = Vector3.MoveTowards(transform.position, target, 4 * Time.deltaTime);
            Vector3 delta = transform.position - previous; previous = transform.position;
            float speed = Time.deltaTime > 0 ? delta.magnitude / Time.deltaTime : 0;
            if (interpolate && delta.sqrMagnitude > .00001f) transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(delta), 12 * Time.deltaTime);
            phase += Time.deltaTime * Mathf.Min(10, speed * 4);
            float angle = speed > .05f ? Mathf.Sin(phase) * 28 : 0;
            leftLeg.localRotation = Quaternion.Euler(angle, 0, 0); rightLeg.localRotation = Quaternion.Euler(-angle, 0, 0);
            leftArm.localRotation = Quaternion.Euler(-angle - (interpolate ? 35 : 0), 0, 0); rightArm.localRotation = Quaternion.Euler(angle - (interpolate ? 35 : 0), 0, 0);
        }
        private void OnGUI()
        {
            if (!interpolate || health <= 0 || Camera.main == null) return;
            GUI.matrix = Matrix4x4.identity;
            Vector3 screen = Camera.main.WorldToScreenPoint(transform.position + Vector3.up * 2.2f);
            if (screen.z <= 0) return;
            Color old = GUI.color;
            GUI.color = new Color(.12f, .13f, .14f, .9f);
            GUI.DrawTexture(new Rect(screen.x - 27, Screen.height - screen.y - 8, 54, 6), Texture2D.whiteTexture);
            GUI.color = Time.unscaledTime < hitUntil ? Color.yellow : new Color(.9f, .3f, .24f);
            GUI.DrawTexture(new Rect(screen.x - 26, Screen.height - screen.y - 7, 52 * Mathf.Clamp01(health / (float)Mathf.Max(1, maximumHealth)), 4), Texture2D.whiteTexture);
            GUI.color = old;
            GUI.Label(new Rect(screen.x - 30, Screen.height - screen.y, 60, 25), health + " HP");
        }
    }
}
