using UnityEngine;

/// Serialized clip banks for the imported Free Weapon Sound Effects pack.
/// Lives in Resources so PlayerCombat can load it without scene wiring.
[CreateAssetMenu(menuName = "Tactical/Weapon Audio Library", fileName = "WeaponAudioLibrary")]
public class WeaponAudioLibrary : ScriptableObject
{
    [System.Serializable]
    public class WeaponSet
    {
        public string weaponName;

        [Header("Gunshots")]
        public AudioClip[] shots;
        public AudioClip[] tails;
        [Range(0f, 1f)] public float shotVolume = 0.80f;
        [Range(0f, 1f)] public float tailVolume = 0.90f;
        [Range(0f, 1f)] public float tailChance = 0.50f;
        public Vector2 shotPitch = new Vector2(0.97f, 1.03f);

        [Header("Handling")]
        public AudioClip[] reloadStages;
        [Range(0f, 2f)] public float reloadVolume = 1.10f;
        public AudioClip[] equip;
        [Range(0f, 3f)] public float equipVolume = 2.20f;
    }

    public WeaponSet p90;
    public WeaponSet m1911;
    public WeaponSet[] additional = new WeaponSet[0];
    public AudioClip explosion;

    public WeaponSet For(string weaponName)
    {
        // Reuse the existing audio banks by weapon type.
        weaponName = weaponName switch
        {
            "AR_W" => "M4_8", "AR_X" => "AK74", "Pistol_R" => "M1911",
            "ShotGun_P" => "Bennelli_M4", "Launcher_G" => "RPG7", "Frag" => "RGD-5",
            _ => weaponName
        };
        if (weaponName == "P90") return p90;
        if (weaponName == "M1911") return m1911;
        if (additional != null)
            foreach (var set in additional)
                if (set != null && set.weaponName == weaponName) return set;
        return null;
    }
}
