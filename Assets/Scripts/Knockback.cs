using System.Collections;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Vurulan karakteri kısa süre geri iter (pompalı, tekme...).
/// NavMeshAgent varsa onunla (duvarlardan geçmez), yoksa transform ile yatayda kaydırır.
/// Kullanım: Knockback.Push(hedef, yön, mesafe, süre).
/// </summary>
public class Knockback : MonoBehaviour
{
    Coroutine routine;
    Vector3 velocity;   // m/sn, ease-out ile azalır
    float timeLeft, duration;

    /// <summary>Hedefi 'direction' yönünde 'distance' metre iter. Üst üste gelen itmeler toplanır.</summary>
    public static void Push(GameObject target, Vector3 direction, float distance, float time = 0.25f)
    {
        if (target == null || distance <= 0.001f) return;
        direction.y = 0f;
        if (direction.sqrMagnitude < 1e-4f) return;
        // Ragdoll'a geçmiş gövdeyi transform ile kaydırma; onu fizik itiyor
        var rd = target.GetComponent<EnemyRagdoll>();
        if (rd != null && rd.IsActive) return;
        var kb = target.GetComponent<Knockback>();
        if (kb == null) kb = target.AddComponent<Knockback>();
        kb.Add(direction.normalized * distance, Mathf.Max(0.05f, time));
    }

    void Add(Vector3 offset, float time)
    {
        // ease-out (1-t)^2: toplam yol = v0 * time / 3  =>  v0 = 3 * mesafe / süre
        velocity += offset * (3f / time);
        duration = Mathf.Max(time, timeLeft);
        timeLeft = duration;
        if (routine == null) routine = StartCoroutine(Run());
    }

    IEnumerator Run()
    {
        var agent = GetComponent<NavMeshAgent>();
        while (timeLeft > 0f)
        {
            float dt = Time.deltaTime;
            float k = timeLeft / duration;            // 1 -> 0
            Vector3 step = velocity * (k * k) * dt;
            if (agent != null && agent.enabled && agent.isOnNavMesh) agent.Move(step);
            else transform.position += step;          // ölüyken (agent kapalı) gövde kayar
            timeLeft -= dt;
            yield return null;
        }
        velocity = Vector3.zero;
        routine = null;
    }

    void OnDisable()
    {
        routine = null;
        velocity = Vector3.zero;
        timeLeft = 0f;
    }
}
