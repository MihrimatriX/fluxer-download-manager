# Mağaza sayfası metinleri

Chrome Web Store, Edge Add-ons ve addons.mozilla.org formlarına yapıştırılacak hazır içerik. Hesap açma ve
yükleme adımları [RELEASING.md](RELEASING.md) içinde. İnceleme ekipleri İngilizce okuduğu için form yanıtları İngilizce.

## Göndermeden önce

- **Doğru zip'i yükle.** Chrome ve Edge'e `fluxer-extension-<sürüm>.zip`, Mozilla'ya `fluxer-extension-firefox-<sürüm>.zip`.
  Kurulu Fluxer'ın içindeki `extension` klasörünü mağazaya gönderme; onda YouTube açık.
- **YouTube (Chrome ve Edge paketi):** Chrome Web Store, "facilitating download of YouTube videos" ifadesini
  [ret nedenleri](https://developer.chrome.com/docs/webstore/troubleshooting) arasında sayıyor. Bu yüzden mağaza paketi YouTube
  sayfalarını, gömülü YouTube oynatıcılarını ve YouTube bağlantılarını Fluxer'a göndermez (`extension/src/youtube.ts`).
  Kalan bir yol var: başka bir sitede "Bu sayfadaki videoyu indir" denirse sayfanın adresi yt-dlp'ye gider ve yt-dlp sayfadaki
  gömülü YouTube videosunu bulabilir. Açıklamalara ve görsellere YouTube yazma.
- **Gizli pencereler (Firefox):** Mozilla'nın [6.3 maddesi](https://extensionworkshop.com/documentation/publish/add-on-policies/)
  gizli pencere verisinin saklanmasını yasaklıyor. Fluxer indirmeleri listesinde tuttuğu için Firefox eklentisi gizli pencerelerde
  çalışmaz (`"incognito": "not_allowed"`).

## Ortak alanlar

| Alan | Değer |
|---|---|
| Ad | Fluxer |
| Kısa açıklama | Paketteki `extDescription` (en, tr) kendiliğinden gelir |
| Gizlilik politikası | `https://mihrimatrix.github.io/fluxer-download-manager/privacy.html` (`site/` master'a girince yayınlanır) |
| Web sitesi | `https://mihrimatrix.github.io/fluxer-download-manager/` |
| Destek | `https://github.com/MihrimatriX/fluxer-download-manager/issues` |

### Görseller (`docs/store/`)

| Dosya | Boyut | Nerede |
|---|---|---|
| `popup-downloads-{en,tr}.png`, `popup-page-{en,tr}.png` | 1280 × 800 | Ekran görüntüsü (Chrome'da en az bir tane zorunlu) |
| `tile-{en,tr}.png` | 440 × 280 | Küçük tanıtım görseli (isteğe bağlı) |
| `logo-300.png` | 300 × 300 | Edge logosu |

Görüntüler gerçek popup'ın örnek verilerle çekilmiş hali. Popup'ın görünümü değişirse yenilenmeli.

## Açıklama (English)

```
Fluxer hands your browser's downloads to the Fluxer download manager for Windows, which splits files across several connections, resumes them after a dropped connection and keeps everything in one list.

This extension needs the free, open-source Fluxer app. Get it from https://mihrimatrix.github.io/fluxer-download-manager/

What you can do:
• Catch downloads as they start. A small card gives you 3 seconds to leave a file in the browser, and holding Alt while you click skips Fluxer for that link.
• See your running downloads from the toolbar, and pause, resume or open them there.
• List the files and images a page links to, filter them by type and send them together.
• Send a link, an image or a whole page from the right-click menu, or put a link in the night queue.
• Turn capturing off for a site, for an hour or for small files.

Privacy: the extension talks only to the Fluxer app on your own computer. There are no accounts, no analytics and no servers.
```

## Açıklama (Türkçe)

```
Fluxer, tarayıcındaki indirmeleri Windows için Fluxer indirme yöneticisine devreder. Fluxer dosyaları birden çok bağlantıyla indirir, bağlantı kopunca kaldığı yerden sürdürür ve hepsini tek listede tutar.

Bu eklenti ücretsiz ve açık kaynaklı Fluxer uygulamasıyla çalışır. Uygulama: https://mihrimatrix.github.io/fluxer-download-manager/

Neler yapabilirsin:
• Başlayan indirmeleri yakala. Küçük bir kart, dosyayı tarayıcıda bırakman için 3 saniye tanır; tıklarken Alt'a basılı tutarsan o bağlantı Fluxer'a gitmez.
• Süren indirmeleri araç çubuğundan gör, duraklat, sürdür ya da aç.
• Sayfanın bağlantı verdiği dosya ve görselleri listele, türüne göre süz ve birlikte gönder.
• Sağ tık menüsünden bir bağlantıyı, görseli ya da sayfayı gönder veya bağlantıyı gece kuyruğuna ekle.
• Yakalamayı bir site için, bir saatliğine ya da küçük dosyalar için kapat.

Gizlilik: eklenti yalnızca kendi bilgisayarındaki Fluxer uygulamasıyla konuşur. Hesap, kullanım ölçümü ya da sunucu yok.
```

## Tek amaç (Single purpose)

```
Hand downloads from the browser to the Fluxer download manager installed on the same computer.
```

## İzin gerekçeleri

| İzin | Form yanıtı |
|---|---|
| `downloads` | Pauses a download the user started, hands it to the Fluxer app and removes it from the browser once Fluxer accepts it. If Fluxer declines, the browser continues the download. |
| `nativeMessaging` | The only channel to the Fluxer app on the user's computer. The extension has no server. |
| `cookies` | Passes the cookies for a download's own address and page to the local Fluxer app, so files behind a sign-in can be downloaded. |
| `webRequest` | Reads response headers to recognise video and audio streams on the current page, and notes which tab a link was opened from so a download is matched to the right page. It does not block or change requests. |
| `contextMenus` | Adds "Download with Fluxer" and related items to the right-click menu. |
| `storage` | Keeps the user's settings and today's download count, and the media found on open tabs for the session. |
| `notifications` | Tells the user when Fluxer cannot be reached and the download stays in the browser. |
| `alarms` | Reconnects to the Fluxer app if it was closed and opened again. |
| `clipboardRead` (optional) | Requested only when the user clicks the paste button in the popup. |
| Host access `<all_urls>` | Downloads can start on any site. Needed to read the cookies for a download's address, notice media streams, and show the 3-second "leave in browser" card on the page. |

**Uzak kod (remote code):** `No, I am not using remote code`. Bütün betikler paketin içinde.

## Veri kullanımı

Veri geliştiriciye gitmese de yerel uygulamaya veriliyor, o yüzden açıkça işaretle. Formdaki adlar biraz farklı olabilir.

- **Kimlik doğrulama bilgisi** (Authentication information): indirme adresinin çerezleri.
- **Web geçmişi** (Web history): indirmenin adresi ve geldiği sayfa.
- **Site içeriği** (Website content): sayfadaki dosya bağlantıları ve medya adresleri.

Onay kutularının üçü de doğru: veri satılmıyor, tek amaç dışında kullanılmıyor, kredi değerlendirmesinde kullanılmıyor.

Firefox'ta aynı bilgi manifestten okunur (`extension/scripts/manifest.mjs` → `data_collection_permissions`);
kullanıcı eklentiyi kurarken Firefox bunu gösterip onay ister.
