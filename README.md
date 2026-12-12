# Dexter

Unity 6 ile geliştirilen, Fortnite / yeni GTA tarzında üçüncü şahıs (TPS) aksiyon prototipi.
Karakter kontrolcüsü, silahlar, siper sistemi, düşman yapay zekası ve vuruş hissi sistemleri içerir.

> Proje hâlâ geliştirme aşamasında bir prototiptir.

## Özellikler

**Karakter ve kamera**
- Yürüme, koşma, sprint, çömelme, zıplama; yere inmeden hemen önce başlayan iniş animasyonu
- Omuz üstü orbit kamera: omuz değiştirme, nişanda yakınlaşma ve FOV, duvar ve engel çarpışması
- Gamepad ve klavye/fare desteği (yeni Input System)

**Silahlar**
- **Tabanca:** kalçadaki kılıftan nişan alınca ele gelir, hip-fire desteği
- **Pompalı:** sırttan çekme / sırta takma animasyonları, iki elle tutuş (sol el IK), 8 saçma, mesafeye göre azalan hasar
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
- Vurulduğu bölgeye göre ölüm devrilmesi
- Uzuv koparma: güçlü ve öldüren vuruşta kol, bacak veya kafa kopar; hafif kan efekti ve yerde leke

**Arayüz**
- Canvas tabanlı can barı: yumuşak dolum, hasar izi, düşük canda yanıp sönme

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

  `Neutral Idle`, `Walking`, `Running`, `Sprint`, `Crouching Idle`, `Crouched Walking`, `Jump`, `Falling Idle`, `Falling To Landing`, `Pistol Idle`, `Pistol Walk`, `Pistol Walk Backward`, `Pistol Strafe(1)`, `Taking Cover`, `Left Cover Sneak`, `Right Cover Sneak`, `Mma Kick`, `Rifle Idle`, `Rifle Aiming Idle`, `Rifle Pull Out`, `Rifle Put Away` (hepsi `.fbx`)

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
    ShootingTarget.cs      Düşman canı, ölüm ve yeniden doğma
    HitZone.cs             Kafa/gövde hasar çarpanı
    HitReaction.cs         Prosedürel vuruş tepkileri
    Dismemberment.cs       Uzuv koparma
    BloodFX.cs             Prosedürel kan efektleri
    PlayerHealth.cs        Oyuncu canı, yenilenme, ölüm
    HealthBarUI.cs         Canvas can barı
    Testing/ClaudePlayTester.cs   Editörde otomatik oynanış testi aracı
  AnimatorControllers/     Oyuncu animator'ı (Base + Rifle Upper katmanı)
  Animations/              Mixamo animasyonları
  Scenes/SampleScene.unity Test sahnesi
```

## Lisans ve üçüncü parti içerik

- **Animasyonlar ve karakter:** [Mixamo](https://www.mixamo.com) (Adobe), repoda yok
- **Silah modelleri:** Unity Asset Store, *Low Poly Pistol Weapon Pack 2* ve *Low Poly ShotGun Weapon Pack 2*, repoda yok

Bu içerikler kendi lisanslarına tabidir. Repodaki kaynak kod (`Assets/Scripts`) projenin kendi kodudur.
