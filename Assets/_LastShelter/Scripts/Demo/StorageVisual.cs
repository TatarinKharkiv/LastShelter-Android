using UnityEngine;

namespace LastShelter
{
    public sealed class StorageVisual : MonoBehaviour
    {
        private int level;
        private Transform geometry;
        private Material wood, metal, accent;
        public static StorageVisual Create(Material wood, Material metal, Material accent)
        {
            var root = new GameObject("Shelter storage"); root.transform.position = new Vector3(1, 0, 1);
            var collider = root.AddComponent<BoxCollider>(); collider.center = new Vector3(0, .55f, 0); collider.size = new Vector3(1.8f, 1, .9f);
            var visual = root.AddComponent<StorageVisual>(); visual.wood = wood; visual.metal = metal; visual.accent = accent;
            return visual;
        }
        public void Apply(int nextLevel)
        {
            if (level == nextLevel) return;
            level = nextLevel;
            if (geometry != null) { geometry.gameObject.SetActive(false); Destroy(geometry.gameObject); }
            geometry = new GameObject("Storage level " + level).transform; geometry.SetParent(transform, false);
            for (int shelf = 0; shelf < level; shelf++)
            {
                float y = .24f + shelf * .34f;
                BaseVisual.Part(geometry, "Shelf", new Vector3(0, y, 0), new Vector3(1.75f, .06f, .88f), metal);
                for (int crate = -1; crate <= 1; crate++)
                {
                    BaseVisual.Part(geometry, "Supply crate", new Vector3(crate * .54f, y + .17f, 0), new Vector3(.48f, .28f, .68f), wood);
                    BaseVisual.Part(geometry, "Crate label", new Vector3(crate * .54f, y + .17f, -.35f), new Vector3(.15f, .09f, .02f), accent);
                }
            }
            for (int x = -1; x <= 1; x += 2) for (int z = -1; z <= 1; z += 2)
                BaseVisual.Part(geometry, "Rack post", new Vector3(x * .84f, .55f, z * .4f), new Vector3(.06f, 1, .06f), metal);
        }
    }
}
