# TunelTR

Windows için hafif bir **DPI aşma ve bölünmüş tünelleme** programı. Discord için hazır ayarlı gelir.
Sürücü kurmaz, yönetici izni istemez.

> **TunelTR gerçek bir VPN değildir.** IP adresinizi gizlemez, trafiğinizi başka bir ülkeden geçirmez.
> Bu sayede hız ve ping kaybı olmaz.

![Ana sayfa](docs/ana-sayfa.png)

## Kurulum

1. [Son sürüm sayfasından](https://github.com/Prefectt/TunelTR/releases/latest) `TunelTR.exe` dosyasını indirin.
2. Dosyayı kalıcı bir klasöre koyun (örneğin `Belgeler\TunelTR`). `Program Files` içine koymayın,
   yoksa uygulama içinden güncelleme yapılamaz.
3. `TunelTR.exe` dosyasını çift tıklayarak açın. Kurulum sihirbazı yoktur.

**Gereksinim:** Windows 10 veya 11. Gerekli .NET Framework Windows ile birlikte gelir.

### Windows veya antivirüs uyarı verirse

Program ücretli bir kod imzalama sertifikasına sahip olmadığı için uyarı çıkabilir.

- **SmartScreen** ("Windows kişisel bilgisayarınızı korudu"): **Ek bilgi** > **Yine de çalıştır**.
- **Kaspersky ve benzerleri:** program Windows proxy ayarını değiştirdiği için engellenebilir.
  Antivirüsün karantina veya engellenenler listesine bakın; dosyaya güveniyorsanız istisna ekleyin.

Yalnızca bu deponun Releases sayfasından indirdiğiniz dosyaya güvenin. İsterseniz kaynak koddan kendiniz derleyebilirsiniz.

## İlk kullanım

1. Başka bir VPN veya proxy programı açıksa kapatın.
2. Ortadaki **BAĞLAN** düğmesine basın. Program operatörünüz için en iyi yöntemi kendisi arar;
   hiçbiri çalışmazsa bağlanmaz.
3. Durum **Bağlı** olunca **Discord'u yeniden başlat** düğmesine basın.

Bağlantıyı kesmek için aynı düğmeye (**KES**) tekrar basın. Eski internet ayarınız geri gelir.

## Kullanım kılavuzu

### Ana Sayfa

| Öğe | Ne yapar |
|---|---|
| BAĞLAN / KES | Tüneli açar ya da kapatır |
| Tünelden geçen / Doğrudan giden | Bağlantı sayaçları |
| Windows açılınca başlat | Bilgisayar açılınca TunelTR sağ alttaki simgede başlar |
| Program açılınca otomatik bağlan | Açılışta BAĞLAN'a basmanıza gerek kalmaz |
| Discord'u yeniden başlat | Discord'u kapatıp tekrar açar |

Bilgisayar açılınca hiçbir şeye dokunmadan bağlanmak için iki anahtarı da açın.

### Uygulamalar (bölünmüş tünelleme)

Hangi programların tünelden geçeceğini seçersiniz. Değişiklik anında uygulanır.

- **Sadece seçtiklerim:** yalnızca işaretlediğiniz programlar tünelden geçer (önerilen).
- **Seçtiklerim hariç:** işaretlediklerinizin dışındaki her şey tünelden geçer.
- **Sistem geneli:** Windows proxy ayarını kullanan tüm programlar tünelden geçer.

Listede programınız yoksa önce programı açıp **Yenile**'ye basın ya da **+ .exe ekle** ile dosyasını seçin.

### Siteler

![Siteler](docs/siteler.png)

Buraya eklediğiniz alan adları ve alt alan adları, hangi programdan açılırsa açılsın seçili moda dahil edilir.
Örneğin tarayıcıdan `discord.com` açmak için Discord adresleri hazır gelir.

### Günlük

Hangi yöntemin seçildiğini, tünelden geçen bağlantıları ve hataları gösterir. Sorun bildirirken bu sayfadaki
satırları ekleyin (paylaşmadan önce ziyaret ettiğiniz adresleri kontrol edin).

### Sağ alttaki simge

Pencereyi kapatmak programı kapatmaz. Simgeye çift tıklayınca pencere açılır; tamamen kapatmak için
simgeye sağ tıklayıp **Çıkış** deyin. Görev Yöneticisi'nde birden fazla TunelTR görünmesi normaldir
(tünel, internet ayarını koruyan küçük bekçi ve açıksa pencere).

## Güncelleme

Uygulamada **Güncellemeleri denetle** düğmesine basın. Yeni sürüm varsa indirilir, imzası doğrulanır,
kurulur ve program yeniden başlar. İmzası tutmayan dosya kurulmaz.

## Kaldırma

1. **Windows açılınca başlat** anahtarını kapatın.
2. Simgeye sağ tıklayıp **Çıkış** deyin.
3. `TunelTR.exe` dosyasını ve ayar klasörünü (`%APPDATA%\TunelTR`) silin.

## Sorun giderme

| Sorun | Çözüm |
|---|---|
| İnternet açılmıyor | TunelTR'yi açıp **Çıkış** deyin. Düzelmezse Windows Ayarlar > Ağ ve İnternet > Proxy bölümünden proxy'yi kapatın |
| "Bağlanılamadı" uyarısı | İnterneti kontrol edin, başka VPN/proxy programlarını kapatın, antivirüsün engellemediğine bakın |
| Discord "güncelleme denetleniyor"da kalıyor | TunelTR bağlıyken **Discord'u yeniden başlat** deyin |
| Bir oyun etkilenmiyor | Oyunların çoğu Windows proxy ayarını kullanmaz; TunelTR bunlarda işe yaramaz |

## Nasıl çalışır

Bilgisayarınızda yalnızca kendinizin erişebildiği yerel bir proxy (`127.0.0.1`) açılır ve Windows proxy
ayarı ona yönlendirilir. Tünele giren bağlantılarda alan adı şifreli DNS (DoH) ile çözülür ve TLS el
sıkışmasının ilk paketi parçalanır. Trafiğin şifresi çözülmez, hiçbir sunucumuza veri gönderilmez.

## Sınırlar

- Test edilen operatör: **Turkcell** (Discord ve sesli sohbet sorunsuz). Diğer operatörlerde denenmedi.
- UDP trafiği (sesli sohbet dahil) tünelden geçmez, doğrudan gider. Operatörünüz sesi ayrıca engelliyorsa
  TunelTR bunu çözmez.
- IP adresi düzeyindeki engeller bu yöntemle aşılamaz.

## Geliştiriciler için

Ek araç gerekmez; Windows'taki .NET Framework derleyicisi kullanılır.

```powershell
powershell -ExecutionPolicy Bypass -File .\derle.ps1
```

Yeni sürüm yayınlamak (imzalı):

```powershell
powershell -ExecutionPolicy Bypass -File .\yayinla.ps1 -Depo Prefectt/TunelTR -Surum 1.0.1
```

Sonra GitHub'da `v1.0.1` etiketli bir Release açıp **aynı derlemeden çıkan** `TunelTR.exe` ve
`TunelTR.exe.sig` dosyalarını yükleyin. İmzadan sonra yeniden derlerseniz imza geçersiz olur.

İmza anahtarı `%USERPROFILE%\.tuneltr\imza-anahtari.xml` dosyasındadır. **Yedekleyin, paylaşmayın ve
depoya eklemeyin.** Kendi çatalınızı yayınlayacaksanız `-Depo` değerine kendi deponuzu yazın; kendi
anahtarınız oluşur.
