using UnityEngine;

/// <summary>
/// Bir silahın tüm ayarları. Silah objesinin köküne eklenir.
/// WeaponHolster bu bileşenleri yuvalara göre yönetir, PistolShooter aktif silahın değerleriyle ateş eder.
/// </summary>
public class WeaponData : MonoBehaviour
{
    public enum HoldType { Pistol, Rifle }

    [Header("Kimlik")]
    public string displayName = "Silah";
    [Tooltip("Klavyede seçme tuşu (1, 2, ...).")]
    public int slot = 1;
    public HoldType holdType = HoldType.Pistol;

    [Header("Noktalar")]
    public Transform muzzle;
    [Tooltip("İki elli silahlarda sol elin tutacağı nokta (pompa / ön kabza).")]
    public Transform leftHandGrip;
    [Tooltip("Silah kullanılmadığında durduğu yuva (kalça, sırt...).")]
    public Transform holsterSocket;

    [Header("Duruş (soket içinde)")]
    public Vector3 handLocalPosition = new Vector3(0f, 0.02f, 0.075f);
    public Vector3 handLocalEuler = Vector3.zero;
    public Vector3 holsterLocalPosition = Vector3.zero;
    public Vector3 holsterLocalEuler = Vector3.zero;

    [Header("Atış")]
    [Tooltip("Saçma başına (tek mermili silahta mermi başına) hasar.")]
    public float damage = 25f;
    [Tooltip("Bir atıştaki saçma sayısı (tabanca = 1).")]
    public int pellets = 1;
    [Tooltip("Saçmaların koni açısı (derece).")]
    public float spreadAngle = 0f;
    public float range = 200f;
    [Tooltip("Hasar bu mesafeden sonra azalmaya başlar.")]
    public float falloffStart = 1000f;
    [Tooltip("Bu mesafede hasar minimuma iner.")]
    public float falloffEnd = 1000f;
    [Range(0f, 1f)] public float falloffMinMultiplier = 1f;
    [Tooltip("Saniyede atış.")]
    public float fireRate = 5f;
    public int magazineSize = 12;
    public float reloadTime = 1.3f;
    public float hitForce = 6f;
    [Tooltip("Tam isabette düşmanı geri itme mesafesi (m). Saçmalı silahta isabet eden saçma oranıyla ölçeklenir.")]
    public float knockback = 0f;
    [Tooltip("Geri itmenin süresi (sn).")]
    public float knockbackTime = 0.25f;

    [Header("Geri tepme")]
    public float recoilUp = 1.6f;
    public float recoilSide = 0.5f;
    public float weaponKickBack = 0.03f;
    public float weaponKickUp = 3f;
    [Tooltip("Üst gövde tepmesinin çarpanı.")]
    public float bodyRecoilScale = 1f;
    [Tooltip("Crosshair'e eklenen açıklık (piksel).")]
    public float crosshairExtra = 0f;

    [Header("His (vuruş hissi)")]
    [Tooltip("Ateşte kamera sarsıntısı (0-1). Tabanca ~0.15, pompalı ~0.6")]
    [Range(0f, 1f)] public float cameraShake = 0.15f;
    [Tooltip("Ateşte anlık FOV genişlemesi (derece); 'patlama' hissi verir")]
    public float fovPunch = 0f;
    [Tooltip("Ağır isabette oyunun kısa süre donması (sn). 0 = kapalı")]
    public float hitStop = 0f;
    [Tooltip("Hit-stop için gereken en az isabet hasarı")]
    public float hitStopMinDamage = 50f;
    [Tooltip("Öldürdüğü düşmanın ragdoll itme çarpanı")]
    public float ragdollForceMultiplier = 1f;

    [Header("Ses")]
    public AudioClip fireSound;
    public AudioClip reloadSound;
    [Tooltip("Atıştan sonra çalan mekanizma sesi (pompa çekme vb.)")]
    public AudioClip cycleSound;
    public float cycleDelay = 0.35f;
    [Range(0f, 1f)] public float fireVolume = 1f;

    /// <summary>Şarjördeki mermi (silah değiştirince korunur).</summary>
    [System.NonSerialized] public int ammo = -1;
}
