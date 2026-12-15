# Dexter

Unity 6 ile geliştirilen, Fortnite / yeni GTA tarzında üçüncü şahıs (TPS) aksiyon prototipi.
Karakter kontrolcüsü, silahlar, siper sistemi, düşman yapay zekası, ragdoll, infaz (takedown) ve vuruş hissi sistemleri içerir.

> Proje hâlâ geliştirme aşamasında bir prototiptir.

## Özellikler

**Karakter ve kamera**
- Yürüme, koşma, sprint, çömelme, zıplama; yere inmeden hemen önce başlayan iniş animasyonu
- Omuz üstü orbit kamera: omuz değiştirme, nişanda yakınlaşma ve FOV, duvar ve engel çarpışması
- Gamepad ve klavye/fare desteği (yeni Input System)

**Silahlar**
- **Tabanca:** kalçadaki kılıftan nişan alınca ele gelir, hip-fire desteği
- **Pompalı:** sırttan çekme / sırta takma animasyonları, iki elle tutuş (sol el IK), 8 saçma, mesafeye göre azalan hasar, koşarken tüfek koşusu, reload animasyonu
- **Pompalı hissi:** atış ve pompa sesi, kamera sarsıntısı, anlık FOV vuruşu, ağır isabette kısa hit-stop, güçlü geri itme
- Silah değiştirme, şarjör ve reload, mermi izi, namlu ışığı, isabet işareti (kafada kırmızı)
- Kamera ve üst gövde geri tepmesi; namlunun crosshair'e dönmesi için prosedürel aim offset
- Yakın dövüş tekmesi (yakındaki düşmana otomatik döner, geri iter)

**Siper sistemi (GTA tarzı)**
- Alçak ve yüksek siper algılama, duvar boyunca kayma, kenar durağı
- Alçak siperde ayağa kalkıp ateş, yüksek siperde kenardan eğilip ateş

**Düşman yapay zekası (NavMesh)**
- Görüş alanı ve görüş çizgisi ile algılama; kovalama, ateş etme
- Otomatik üretilen siper noktalarını kullanma: sipere koşma, saklanma, dışarı çıkıp ateş etme
- Siper açığa çıkınca yeni siper arama (kararlılık toleranslı)

**Vuruş hissi**
- Prosedürel vuruş tepkileri: kafa, gövde, kol ve bacağa göre farklı savrulma (yaylı kemik darbeleri)
- Bacaktan vurulan yavaşlar, vurulan düşmanın ateşi gecikir
- **Ragdoll:** ölünce çalışma anında kurulan fizik iskeletine geçer, vurulan kemikten vuruş yönünde savrulur; cesede ateş edince de itilir
- Uzuv koparma: güçlü ve öldüren vuruşta kol, bacak veya kafa kopar; hafif kan efekti ve yerde leke

**İnfaz (takedown)**
- Bacaklara yeterli hasar (varsayılan 70) birikince düşman çöker, ateşi keser; 5 sn içinde yanına gidip **E** ile infaz
- Çöküş şansa bağlı iki halden biri:
  - **Diz çöker → Stomp:** oyuncu tekmeyle sırtüstü devirir
  - **Ayakta sersemler → Kabza + kafa:** kabzayla kafaya vurup namluyu dayayarak kafaya sıkar (RDR2 tarzı); elde silah yoksa kafaya tekme
- Animasyonlar kare kare eşleştirilmiş; darbe anında yavaş çekim + kamera sarsıntısı, sonra ragdoll devralır

**Arayüz**
- Canvas tabanlı can barı: yumuşak dolum, hasar izi, düşük canda yanıp sönme
- Sağ üstte öldürme sayacı: her öldürmede zıplar, altında **+1 / +1 KAFADAN / +1 İNFAZ** etiketi

## Kontroller

| Eylem | Klavye / Fare | Gamepad |
|---|---|---|
| Hareket | WASD | Sol analog |
| Bakış | Fare | Sağ analog |
| Sprint | Sol Shift | Sol analoğa bas |
| Yürüme | Sol Alt | – |
| Zıplama | Space | A / Çarpı |
| Çömelme | C / Sol Ctrl | B / Daire |
| Nişan | Sağ tık | LT / L2 |
| Ateş | Sol tık | RT / R2 |
| Reload | R | X / Kare |
| Siper al / bırak | Q | RB / R1 |
| Omuz değiştir | V | Sağ analoğa bas |
| Tekme | F | Y / Üçgen |
| İnfaz (çöken düşmana yakınken) | E | Y / Üçgen |
| Silah seç | 1, 2 / Fare tekerleği | D-pad yukarı |
| Pompalıyı sırta tak / çek | H | D-pad aşağı |

## Gereksinimler

- **Unity 6000.6.10f1** (Unity 6), Universal Render Pipeline
- Paketler: Input System, AI Navigation (`com.unity.ai.navigation`)
- **Git LFS** (modeller ve dokular LFS ile saklanıyor)

## Kurulum

```bash
git lfs install
git clone https://github.com/haktandincel/Dexter.git
```

1. Aşağıdaki **Gerekli assetler** bölümündeki dosyaları indirip belirtilen klasörlere koy. Bunu projeyi Unity'de **ilk kez açmadan önce** yap: animasyonların `.meta` dosyaları repoda duruyor, FBX'ler yerine konunca import ayarları ve sahnedeki bağlantılar kendiliğinden doğru gelir.
2. Unity Hub → **Add project from disk** → klonlanan `Dexter` klasörünü seç.
3. Asset Store paketlerini import et (aşağıda).
4. `Assets/Scenes/SampleScene.unity` sahnesini aç ve Play'e bas.

## Gerekli assetler

Lisansları gereği üçüncü parti içerik bu repoda **yer almıyor**. Kaynak kodu, sahne, animator, materyaller ve ayar dosyaları repoda; modelleri ve animasyonları kendin edinmen gerekiyor.

**Unity Asset Store** (Window → Package Manager → My Assets üzerinden import et, URP sürümünü seç):
- *Low Poly Pistol Weapon Pack 2* → `Assets/Low Poly Pistol Weapon Pack 2/`
- *Low Poly ShotGun Weapon Pack 2* → `Assets/Low Poly ShotGun Weapon Pack 2/`

**Mixamo** ([mixamo.com](https://www.mixamo.com), ücretsiz Adobe hesabı):
- Karakter: Mixamo'nun varsayılan karakteri (Y Bot / Alpha), FBX → `Assets/Models/Characters/character.fbx`
- Animasyonlar → `Assets/Animations/PlayerAnimations/`, dosya adları aşağıdakilerle **birebir aynı** olmalı (`.meta` dosyaları bu isimlere bağlı):

  `Neutral Idle`, `Walking`, `Running`, `Sprint`, `Crouching Idle`, `Crouched Walking`, `Jump`, `Falling Idle`, `Falling To Landing`, `Pistol Idle`, `Pistol Walk`, `Pistol Walk Backward`, `Pistol Strafe(1)`, `Taking Cover`, `Left Cover Sneak`, `Right Cover Sneak`, `Mma Kick`, `Rifle Idle`, `Rifle Aiming Idle`, `Rifle Pull Out`, `Rifle Put Away`, `Rifle Run`, `Reloading`, `Stomp`, `Rifle Kneel Hit To Back`, `Smash`, `Dizzy Idle` (hepsi `.fbx`)

> Animasyonları "Without Skin" olarak, karakteri "With Skin" olarak indir. Farklı isimle kaydedilen dosyalarda animator bağlantıları kopar.

## Proje yapısı

```
Assets/
  Scripts/
    PlayerMovement.cs      TPS karakter kontrolcüsü (TPSCharacterController)
    PlayerCam.cs           Omuz üstü kamera, crosshair (TPSCamera)
    PistolShooter.cs       Hitscan atış, saçma, efektler, mermi (tüm silahlar)
    WeaponData.cs          Silah başına ayarlar
    WeaponHolster.cs       Envanter, kılıf/sırt, silah değiştirme, tüfek animasyon akışı
    AimOffset.cs           Namluyu crosshair'e çeviren omurga düzeltmesi
    UpperBodyRecoil.cs     Üst gövde geri tepme yayı
    LeftHandIK.cs          İki elli silahlarda sol el IK
    MeleeKick.cs           Tekme
    CoverSystem.cs         Oyuncu siper sistemi
    CoverPointSystem.cs    Düşmanlar için siper noktası üretimi
    EnemyAI.cs             NavMesh düşman yapay zekası
    ShootingTarget.cs      Düşman canı, ölüm, yeniden doğma, ölüm olayı (kill türü)
    EnemyRagdoll.cs        Çalışma anında kurulan ragdoll, vuruş itmesi
    Knockback.cs           Pompalı / tekme geri itmesi
    TakedownSystem.cs      İnfazlar: stomp, kabza + kafa atışı, kafaya tekme
    KillCounterUI.cs       Öldürme sayacı
    HitZone.cs             Kafa/gövde hasar çarpanı
    HitReaction.cs         Prosedürel vuruş tepkileri
    Dismemberment.cs       Uzuv koparma
    BloodFX.cs             Prosedürel kan efektleri
    PlayerHealth.cs        Oyuncu canı, yenilenme, ölüm
    HealthBarUI.cs         Canvas can barı
    Testing/ClaudePlayTester.cs   Editörde otomatik oynanış testi aracı
  AnimatorControllers/     Oyuncu animator'ı (Base + Rifle Upper katmanı)
  Animations/              Mixamo animasyonları
  Audio/                   Prosedürel üretilmiş pompalı sesleri (atış, pompa)
  Scenes/SampleScene.unity Test sahnesi
```

## Lisans ve üçüncü parti içerik

- **Animasyonlar ve karakter:** [Mixamo](https://www.mixamo.com) (Adobe), repoda yok
- **Silah modelleri:** Unity Asset Store, *Low Poly Pistol Weapon Pack 2* ve *Low Poly ShotGun Weapon Pack 2*, repoda yok

Bu içerikler kendi lisanslarına tabidir. Repodaki kaynak kod (`Assets/Scripts`) ve `Assets/Audio` altındaki sesler projenin kendi içeriğidir.

## Claude Code

Proje kökünde [Claude Code Game Studios](https://github.com/donchitos/claude-code-game-studios) şablonunun dosyaları var (`CLAUDE.md`, `project.yaml`, `docs/`, `design/`, `production/`). Claude Code'u proje klasöründe açıp `/start` ile kullanılabilir.
