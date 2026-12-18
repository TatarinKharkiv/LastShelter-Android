using UnityEngine;

namespace LastShelter
{
    // Декоративные части не имеют коллизий: физика остаётся на одном корневом BoxCollider.
    public sealed class BaseVisual : MonoBehaviour
    {
        private Transform geometry, doorLeaf, hpFill, damage;
        private GameObject hpRoot;
        private BoxCollider solid;
        private Material wood, stone, metal, accent;
        private string kind;
        private int level;
        private float doorHeight;
        private bool open;

        public static BaseVisual Create(BuildingState state, Material wood, Material stone, Material metal, Material accent)
        {
            var root = new GameObject("Base " + state.definitionId + " · " + state.id);
            var visual = root.AddComponent<BaseVisual>();
            visual.wood = wood; visual.stone = stone; visual.metal = metal; visual.accent = accent;
            visual.solid = root.AddComponent<BoxCollider>();
            visual.kind = state.definitionId;
            bool barrier = DoorRules.IsBarrier(state);
            visual.solid.center = new Vector3(0, barrier ? 1.3f : state.definitionId == "workbench" ? .5f : .08f, 0);
            visual.solid.size = barrier ? new Vector3(1.9f, 2.4f, .2f) : state.definitionId == "workbench" ? new Vector3(1.4f, 1, 1.2f) : new Vector3(1.9f, .16f, 1.9f);
            visual.Apply(state, 1, false, true);
            return visual;
        }
        public void Apply(BuildingState state, int maximumHealth, bool selected, bool snap = false)
        {
            transform.position = new Vector3(state.gridX * 2, 0, state.gridZ * 2);
            transform.rotation = Quaternion.Euler(0, state.rotation * 90, 0);
            open = state.isOpen;
            if (level != state.level) { level = state.level; Rebuild(); }
            solid.enabled = kind == "door" ? DoorRules.Blocks(state) : true;
            if (snap) { doorHeight = open ? 2.5f : 0; UpdateLeaf(); }
            float fraction = Mathf.Clamp01(state.health / (float)Mathf.Max(1, maximumHealth));
            hpRoot.SetActive(selected || fraction < .999f);
            hpFill.localScale = new Vector3(1.3f * fraction, .07f, .05f);
            hpFill.localPosition = new Vector3(-.65f + .65f * fraction, 0, -.025f);
            damage.gameObject.SetActive(fraction < .5f);
        }
        private void Update()
        {
            if (doorLeaf == null) return;
            doorHeight = Mathf.MoveTowards(doorHeight, open ? 2.5f : 0, Time.deltaTime * 4.5f);
            UpdateLeaf();
        }
        private void UpdateLeaf() { if (doorLeaf != null) doorLeaf.localPosition = Vector3.up * doorHeight; }
        private void Rebuild()
        {
            if (geometry != null) { geometry.gameObject.SetActive(false); Destroy(geometry.gameObject); }
            geometry = new GameObject("Geometry level " + level).transform; geometry.SetParent(transform, false);
            doorLeaf = null;
            Material surface = level == 1 ? wood : level == 2 ? stone : metal;
            if (kind == "foundation")
            {
                Part(geometry, "Foundation slab", new Vector3(0, .08f, 0), new Vector3(1.9f, .16f, 1.9f), surface);
                for (int i = 0; i < 6; i++)
                    Part(geometry, "Floor plank", new Vector3(-.78f + i * .31f, .17f, 0), new Vector3(.28f, .035f, 1.82f), surface);
                for (int i = -1; i <= 1; i += 2)
                    Part(geometry, "Edge trim", new Vector3(0, .12f, i * .88f), new Vector3(1.88f, .1f, .07f), metal);
            }
            else if (kind == "workbench")
            {
                Part(geometry, "Worktop", new Vector3(0, .9f, 0), new Vector3(1.4f, .15f, 1.2f), surface);
                for (int x = -1; x <= 1; x += 2) for (int z = -1; z <= 1; z += 2)
                    Part(geometry, "Bench leg", new Vector3(x * .56f, .43f, z * .46f), new Vector3(.14f, .86f, .14f), metal);
                Part(geometry, "Lower shelf", new Vector3(0, .26f, 0), new Vector3(1.15f, .08f, .9f), wood);
                Part(geometry, "Vice", new Vector3(.4f, 1.06f, -.3f), new Vector3(.3f, .18f, .25f), metal);
                Part(geometry, "Tool handle", new Vector3(-.25f, 1.015f, .1f), new Vector3(.55f, .06f, .07f), wood);
                Part(geometry, "Tool head", new Vector3(-.48f, 1.04f, .1f), new Vector3(.12f, .12f, .25f), metal);
            }
            else
            {
                Transform panel = geometry;
                if (kind == "door")
                {
                    doorLeaf = new GameObject("Lift door").transform; doorLeaf.SetParent(geometry, false); panel = doorLeaf;
                    for (int side = -1; side <= 1; side += 2)
                        Part(geometry, "Door track", new Vector3(side * .91f, 1.3f, .04f), new Vector3(.08f, 2.4f, .16f), metal);
                    Part(geometry, "Door lintel", new Vector3(0, 2.52f, 0), new Vector3(1.9f, .08f, .2f), metal);
                }
                if (level == 2)
                {
                    for (int row = 0; row < 6; row++) for (int column = 0; column < 4; column++)
                        Part(panel, "Masonry block", new Vector3(-.69f + column * .46f, .31f + row * .39f, 0), new Vector3(.44f, .37f, .18f), stone);
                }
                else
                {
                    for (int i = 0; i < 8; i++)
                        Part(panel, "Vertical panel", new Vector3(-.82f + i * .235f, 1.3f, 0), new Vector3(.215f, 2.4f, .18f), surface);
                }
                for (int i = 0; i < 3; i++)
                    Part(panel, "Cross brace", new Vector3(0, .4f + i * .9f, -.115f), new Vector3(1.86f, .11f, .045f), level == 1 ? wood : metal);
                if (kind == "door") Part(panel, "Door handle", new Vector3(.55f, 1.2f, -.15f), new Vector3(.2f, .06f, .08f), accent);
            }
            hpRoot = new GameObject("Health bar"); hpRoot.transform.SetParent(geometry, false);
            hpRoot.transform.localPosition = new Vector3(0, kind == "foundation" ? .32f : kind == "workbench" ? 1.3f : 2.8f, -.22f);
            Part(hpRoot.transform, "Health background", Vector3.zero, new Vector3(1.4f, .1f, .045f), metal);
            hpFill = Part(hpRoot.transform, "Health", Vector3.zero, new Vector3(1.3f, .07f, .05f), accent);
            damage = Part(geometry, "Heavy damage mark", new Vector3(0, kind == "foundation" ? .2f : .7f, -.16f),
                kind == "foundation" ? new Vector3(.8f, .025f, .1f) : new Vector3(.06f, .65f, .025f), metal);
            damage.localRotation = Quaternion.Euler(0, 0, 25);
            UpdateLeaf();
        }
        public static Transform Part(Transform parent, string name, Vector3 position, Vector3 size, Material material)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube); part.name = name;
            part.transform.SetParent(parent, false); part.transform.localPosition = position; part.transform.localScale = size;
            part.GetComponent<Renderer>().sharedMaterial = material;
            var collider = part.GetComponent<Collider>(); collider.enabled = false; Destroy(collider);
            return part.transform;
        }
    }
}
