using UnityEngine;

/// <summary>
/// Vücut bölgesi hasar çarpanı. Kafa collider'ına koy (ör. 2x).
/// PistolShooter isabet ettiği collider'da bunu arar.
/// </summary>
public class HitZone : MonoBehaviour
{
    public float damageMultiplier = 2f;
    public bool isHead = true;
}
