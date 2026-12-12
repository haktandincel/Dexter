#if UNITY_EDITOR
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

/// <summary>
/// SADECE EDİTÖR: Play modunda sanal bir gamepad ile senaryo oynatır, durumu log'a yazar ve
/// ekran görüntüsü alır. Build'e girmez.
///
/// Senaryo komutları (";" ile ayrılır):
///   move x y [sn]    sol stick (x: sağ+, y: ileri+). Süre verilirse o kadar bekler.
///   look x y [sn]    sağ stick (kamera döndürme)
///   aim on|off       sol tetik
///   sprint on|off    sol stick'e basma (depar)
///   fire [adet]      sağ tetik (tıklama)
///   jump | crouch | reload | swap   tek basış
///   wait sn          bekle
///   shot isim        Main Camera'dan PNG
///   mark metin       log'a not düş
///   stop             Play modundan çık
/// Çıktılar: <Proje>/Temp/ClaudePreview/playtest_log.txt ve PNG'ler
/// </summary>
public class ClaudePlayTester : MonoBehaviour
{
    [TextArea(3, 10)] public string script = "move 0 1 1.5; aim on; wait 0.5; fire 3; aim off; wait 0.5; shot test";
    public float logInterval = 0.1f;
    public bool stopPlayWhenDone = false;

    public bool Done { get; private set; }

    Gamepad pad;
    GamepadState state;
    readonly StringBuilder log = new StringBuilder();
    string outDir;
    float nextLog;
    float t0;

    TPSCharacterController mover;
    Animator anim;
    PistolShooter shooter;
    WeaponHolster holster;
    TPSCamera cam;
    CoverSystem cover;
    PlayerHealth playerHealth;
    bool god;

    bool prevRunInBackground;

    void Awake()
    {
        // Unity penceresi arka plandayken de Play modu ilerlesin (test sırasında)
        prevRunInBackground = Application.runInBackground;
        Application.runInBackground = true;
    }

    void Start()
    {
        outDir = Path.Combine(Directory.GetCurrentDirectory(), "Temp", "ClaudePreview");
        Directory.CreateDirectory(outDir);

        mover = FindAnyObjectByType<TPSCharacterController>();
        if (mover != null)
        {
            anim = mover.GetComponentInChildren<Animator>();
            shooter = mover.GetComponent<PistolShooter>();
            holster = mover.GetComponent<WeaponHolster>();
            cover = mover.GetComponent<CoverSystem>();
            playerHealth = mover.GetComponent<PlayerHealth>();
        }
        cam = FindAnyObjectByType<TPSCamera>();

        pad = InputSystem.AddDevice<Gamepad>("ClaudeVirtualGamepad");
        pad.MakeCurrent();
        foreach (var other in Gamepad.all) if (other != pad) Line("NOT: başka gamepad bağlı: " + other.displayName);
        state = new GamepadState();
        Push();
        t0 = Time.time;
        Line("START script=\"" + script + "\"");
        StartCoroutine(Run());
    }

    void OnDestroy()
    {
        Application.runInBackground = prevRunInBackground;
        if (pad != null && pad.added) InputSystem.RemoveDevice(pad);
        Flush();
    }

    void Update()
    {
        if (god && playerHealth != null && playerHealth.Health < playerHealth.maxHealth)
            typeof(PlayerHealth).GetProperty("Health").SetValue(playerHealth, playerHealth.maxHealth);
        // Başka bir gamepad (gerçek ya da Steam'in sanal cihazı) Gamepad.current'ı almasın
        if (pad != null && Gamepad.current != pad) pad.MakeCurrent();
        if (Time.time >= nextLog && !Done)
        {
            nextLog = Time.time + logInterval;
            Line(Snapshot());
        }
    }

    // Durumu gerçek bir cihaz olayı gibi kuyruğa at: bir sonraki input güncellemesinde işlenir,
    // böylece wasPressedThisFrame gibi kontroller de doğru çalışır.
    void Push()
    {
        if (pad == null) return;
        InputSystem.QueueStateEvent(pad, state);
        pad.MakeCurrent();
    }

    void SetButton(GamepadButton b, bool down)
    {
        if (down) state.buttons |= (uint)(1 << (int)b);
        else state.buttons &= ~(uint)(1 << (int)b);
    }

    static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

    IEnumerator Tap(GamepadButton b)
    {
        SetButton(b, true); Push();
        yield return Frames(3);
        SetButton(b, false); Push();
        yield return Frames(3);
    }

    IEnumerator TapTrigger(bool right)
    {
        if (right) state.rightTrigger = 1f; else state.leftTrigger = 1f;
        Push();
        yield return Frames(3);
        if (right) state.rightTrigger = 0f; else state.leftTrigger = 0f;
        Push();
        yield return Frames(3);
    }

    static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

    IEnumerator Run()
    {
        // Karakterin ve kameranın yerleşmesi için bir an bekle
        yield return new WaitForSeconds(0.3f);

        var cmds = script.Split(';').Select(c => c.Trim()).Where(c => c.Length > 0).ToArray();
        foreach (var c in cmds)
        {
            var p = c.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
            string op = p[0].ToLowerInvariant();
            Line("CMD " + c);
            switch (op)
            {
                case "move":
                    state.leftStick = new Vector2(F(p[1]), F(p[2]));
                    Push();
                    if (p.Length > 3) yield return new WaitForSeconds(F(p[3]));
                    break;
                case "look":
                    state.rightStick = new Vector2(F(p[1]), F(p[2]));
                    Push();
                    if (p.Length > 3) { yield return new WaitForSeconds(F(p[3])); state.rightStick = Vector2.zero; Push(); }
                    break;
                case "aim":
                    state.leftTrigger = p[1] == "on" ? 1f : 0f;
                    Push();
                    break;
                case "sprint":
                    if (p[1] == "on") yield return Tap(GamepadButton.LeftStick);
                    break;
                case "fire":
                    int n = p.Length > 1 ? int.Parse(p[1]) : 1;
                    float gap = shooter != null ? 1f / shooter.fireRate + 0.02f : 0.25f;
                    for (int i = 0; i < n; i++)
                    {
                        yield return TapTrigger(true);
                        yield return Frames(2);
                        Line("FIRE ammo=" + (shooter != null ? shooter.Ammo.ToString() : "?"));
                        yield return new WaitForSeconds(gap);
                    }
                    break;
                case "jump": yield return Tap(GamepadButton.South); break;
                case "crouch": yield return Tap(GamepadButton.East); break;
                case "reload": yield return Tap(GamepadButton.West); break;
                case "swap": yield return Tap(GamepadButton.RightStick); break;
                case "kick": yield return Tap(GamepadButton.North); break;
                case "weapon":
                    {
                        var wh = mover.GetComponent<WeaponHolster>();
                        if (wh != null && p.Length > 1) wh.SelectSlot(int.Parse(p[1]));
                        Line("WEAPON " + (wh != null && wh.Current != null ? wh.Current.displayName : "?"));
                        break;
                    }
                case "cover": yield return Tap(GamepadButton.RightShoulder); break;
                case "god": god = p.Length < 2 || p[1] == "on"; break;
                case "tp":
                    {
                        var cc = mover.GetComponent<CharacterController>();
                        cc.enabled = false;
                        mover.transform.SetPositionAndRotation(new Vector3(F(p[1]), mover.transform.position.y, F(p[2])),
                            Quaternion.Euler(0f, p.Length > 3 ? F(p[3]) : mover.transform.eulerAngles.y, 0f));
                        cc.enabled = true;
                        yield return Frames(2);
                        break;
                    }
                case "wait": yield return new WaitForSeconds(F(p[1])); break;
                case "aimat": yield return AimAt(p[1], p.Length > 2 ? p[2] : "body"); break;
                case "shot": yield return new WaitForEndOfFrame(); Shot(p.Length > 1 ? p[1] : "shot"); break;
                case "mark": Line("MARK " + c.Substring(4).Trim()); break;
                case "stop": stopPlayWhenDone = true; break;
                default: Line("UNKNOWN " + c); break;
            }
            Push();
        }

        state = new GamepadState(); Push();
        yield return new WaitForSeconds(0.2f);
        Line(Snapshot());
        Line("DONE");
        Done = true;
        Flush();
        if (stopPlayWhenDone) UnityEditor.EditorApplication.isPlaying = false;
    }

    // Kamerayı bir objenin kafasına/gövdesine çevirir (TPSCamera.Yaw/Pitch'i doğrudan ayarlar)
    IEnumerator AimAt(string objName, string part)
    {
        var go = GameObject.Find(objName);
        if (go == null || cam == null) { Line("AIMAT bulunamadı: " + objName); yield break; }
        var yawProp = typeof(TPSCamera).GetProperty("Yaw");
        var pitchProp = typeof(TPSCamera).GetProperty("Pitch");
        for (int i = 0; i < 8; i++)
        {
            Vector3 point;
            var headBox = go.transform.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == "HeadHitbox");
            if (part == "head" && headBox != null) point = headBox.position;
            else point = go.transform.position + Vector3.up * 1.1f;
            var c = Camera.main.transform;
            Vector3 d = (point - c.position).normalized;
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float pitch = -Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) * Mathf.Rad2Deg;
            yawProp.SetValue(cam, Mathf.Repeat(yaw, 360f));
            pitchProp.SetValue(cam, pitch);
            yield return null;
        }
        Line(string.Format(CultureInfo.InvariantCulture, "AIMAT {0} {1} yaw={2:F1} pitch={3:F1}", objName, part, cam.Yaw, cam.Pitch));
    }

    string Snapshot()
    {
        var sb = new StringBuilder();
        sb.AppendFormat(CultureInfo.InvariantCulture, "t={0:F2}", Time.time - t0);
        if (mover != null)
        {
            var v = mover.Velocity;
            sb.AppendFormat(CultureInfo.InvariantCulture, " pos=({0:F2},{1:F2},{2:F2}) hSpeed={3:F2} vY={4:F2} yaw={5:F0}",
                mover.transform.position.x, mover.transform.position.y, mover.transform.position.z,
                new Vector2(v.x, v.z).magnitude, v.y, mover.transform.eulerAngles.y);
            sb.Append(" grounded=" + B(mover.IsGrounded) + " aim=" + B(mover.IsAiming) + " sprint=" + B(mover.IsSprinting) + " crouch=" + B(mover.IsCrouching));
        }
        if (anim != null)
        {
            var info = anim.GetCurrentAnimatorStateInfo(0);
            string st = StateName(info.shortNameHash);
            if (anim.IsInTransition(0)) st += "->" + StateName(anim.GetNextAnimatorStateInfo(0).shortNameHash);
            sb.Append(" anim=" + st);
        }
        if (holster != null) sb.Append(" gunInHand=" + B(holster.InHand) + (holster.Current != null ? " weapon=" + holster.Current.displayName + " rifleW=" + holster.RifleWeight.ToString("0.00") + " rifle=" + holster.CurrentRifleState : ""));
        if (shooter != null) sb.Append(" ammo=" + shooter.Ammo + (shooter.IsReloading ? "(reloading)" : "") + (shooter.LastHitInfo.Length > 0 ? " lastHit=\"" + shooter.LastHitInfo + "\"" : ""));
        if (cam != null) sb.AppendFormat(CultureInfo.InvariantCulture, " camPitch={0:F1}", cam.Pitch);
        if (cover != null) sb.Append(" cover=" + (cover.InCover ? (cover.IsLowCover ? "LOW" : "HIGH") : "-"));
        if (playerHealth != null) sb.Append(" hp=" + playerHealth.Health.ToString("0"));
        var ais = FindObjectsByType<EnemyAI>();
        if (ais.Length > 0) sb.Append(" ai=[" + string.Join(",", ais.OrderBy(a => a.name).Select(a => a.name.Replace("Enemy_", "E") + ":" + a.CurrentState)) + "]");
        var targets = FindObjectsByType<ShootingTarget>();
        if (targets.Length > 0) sb.Append(" targets=[" + string.Join(",", targets.OrderBy(x => x.name).Select(x => x.name.Replace("Target_", "").Replace("Enemy_", "E") + ":" + x.Health.ToString("0") + (x.IsDead ? "(dead)" : ""))) + "]");
        return sb.ToString();
    }

    static string B(bool b) => b ? "1" : "0";

    string StateName(int hash)
    {
        foreach (var n in new[] { "Locomotion", "Crouch Hareket", "Aim Hareket", "Jump", "Fall", "Land", "Cover Idle" })
            if (Animator.StringToHash(n) == hash) return n;
        return hash.ToString();
    }

    void Shot(string name)
    {
        var c = Camera.main;
        if (c == null) return;
        int w = 960, h = 540;
        var rt = new RenderTexture(w, h, 24);
        var prev = c.targetTexture;
        c.targetTexture = rt;
        c.Render();
        c.targetTexture = prev;
        RenderTexture.active = rt;
        var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        File.WriteAllBytes(Path.Combine(outDir, "play_" + name + ".png"), tex.EncodeToPNG());
        Destroy(tex);
        rt.Release(); Destroy(rt);
        Line("SHOT play_" + name + ".png");
    }

    void Line(string s) => log.AppendLine(s);

    void Flush()
    {
        if (string.IsNullOrEmpty(outDir)) return;
        File.WriteAllText(Path.Combine(outDir, "playtest_log.txt"), log.ToString());
    }
}
#endif
