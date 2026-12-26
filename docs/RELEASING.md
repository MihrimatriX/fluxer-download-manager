# Yayınlama: imzalama ve eklenti mağazaları

Kod tarafı hazır; aşağıdakiler hesap açmayı ya da ödeme yapmayı gerektirdiği için elle yapılır.

## 1. Kod imzalama (SmartScreen)

`build/pack.ps1` iki yolu destekler, ikisi de yoksa uyarı verip imzasız paketler. vpk, uygulama
exe/dll'lerini (Fluxer.exe, Fluxer.NativeHost.exe dahil) ve `Setup.exe`'yi imzalar ve zaman damgası basar.

### SignPath Foundation (önerilen)
Açık kaynak projelere ücretsiz; ülke şartı belirtmiyor ve sertifika SignPath Foundation adına düzenleniyor. Koşullar
[signpath.org/terms](https://signpath.org/terms) sayfasında. Fluxer'da MIT lisansı, gizlilik politikası, yayınlanmış
sürüm ve otomatik derleme hazır. Kalanlar:

1. GitHub hesabında iki adımlı doğrulamanın açık olduğunu kontrol et (SignPath hesabında da zorunlu).
2. [signpath.org/apply](https://signpath.org/apply) üzerinden başvur. Kabul garantisi yok.
3. Kabul edilince README'ye ve siteye şu bölümü ekle (başlık ve ilk cümle şart; kabulden önce yazma, doğru olmaz):

   ```markdown
   ## Code signing policy

   Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).
   Committers, reviewers and approvers: [MihrimatriX](https://github.com/MihrimatriX).
   Privacy policy: https://mihrimatrix.github.io/fluxer-download-manager/privacy.html
   ```
4. `release.yml`'a SignPath adımını ekle. Fluxer.exe ve Fluxer.NativeHost.exe paketlemeden önce, `Setup.exe` sonra
   imzalanmalı. Her sürüm SignPath'te **elle onay** ister; yani "merge et, kendiliğinden yayınlansın" akışı onayı bekler.

### Azure Artifact Signing
**Bireysel geliştiricilerde yalnızca ABD ve Kanada'ya açık.** Kuruluşlarda da ülke listesi var ve Türkiye listede yok
([koşullar](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart), 25.12.2026'da bakıldı). Uygunsan:

1. Azure aboneliğinde bir **Artifact Signing** hesabı ve bir **Public Trust** sertifika profili oluştur
   (kimlik doğrulaması birkaç gün sürebilir; ücretsiz ve deneme abonelikleri kabul edilmiyor).
2. Bir uygulama kaydı (service principal) aç, ona hesap üzerinde *Artifact Signing Certificate Profile Signer* rolünü ver.
3. GitHub → Settings → Secrets and variables → Actions'a ekle:
   `AZURE_TENANT_ID`, `AZURE_CLIENT_ID`, `AZURE_CLIENT_SECRET`,
   `ARTIFACT_SIGNING_ENDPOINT` (ör. `https://weu.codesigning.azure.net`), `ARTIFACT_SIGNING_ACCOUNT`, `ARTIFACT_SIGNING_PROFILE`.
4. Sonraki etikette CI kendiliğinden imzalar (`release.yml` → "Signing metadata").

Yerelde: `metadata.json` yaz (`Endpoint`, `CodeSigningAccountName`, `CertificateProfileName`), `az login` yap,
`$env:FLUXER_AZURE_SIGN_FILE = "C:\yol\metadata.json"; pwsh build/pack.ps1`.

### Sertifika + signtool
`$env:FLUXER_SIGN_PARAMS = '/fd sha256 /tr http://timestamp.digicert.com /td sha256 /f C:\cert.pfx /p <parola>'`.

## 2. Eklenti mağazaları

`cd extension; npm run build; npm run store` → `extension/store/fluxer-extension-<sürüm>.zip`.
Bu paket `dist-store/` derlemesinden çıkar ve YouTube'u desteklemez (Chrome'un kuralı, `src/youtube.ts`). Göndermeden önce
denemek için `extension/dist-store` klasörünü "Load unpacked" ile yükle; kimliği normal eklentiyle aynıdır, onun yerine geçer.
Mağazalar kendi kimliğini verir ve `key` alanını kabul etmez; zip'te `key` yoktur (geliştirme derlemesi
sabit `dckkomckipcaglacbgfmbgmapfckpkja` kimliğini korur). CI her etikette bu zip'i de release'e ekler.

1. **Chrome Web Store**: geliştirici hesabı (tek seferlik kayıt ücreti) → yeni öğe → zip'i yükle.
   **Edge Add-ons**: Partner Center → Microsoft Edge → zip'i yükle (ücretsiz).
2. Formu [STORE-LISTING.md](STORE-LISTING.md) ile doldur: açıklamalar (en/tr), izin gerekçeleri, veri kullanımı,
   gizlilik politikası ve görseller hazır. Baştaki **"Göndermeden önce"** bölümünü atlama.
3. Yayınlanınca mağazanın verdiği kimlikleri `src/Fluxer.Ipc/Protocol.cs` →
   `AllowedExtensionIds` listesine ekle. `ShellIntegration` native host manifestinin `allowed_origins`'ini
   her açılışta bu listeden yazar; uygulama güncellemesiyle kullanıcılara ulaşır.
4. README'deki "Load unpacked" adımını mağaza bağlantılarıyla değiştir.

### Firefox (addons.mozilla.org)

`npm run store` Firefox için ayrıca `extension/store/fluxer-extension-firefox-<sürüm>.zip` üretir. Firefox 140+ gerekir
(yerleşik veri onayı). Firefox'un kararlı sürümü imzasız eklentiyi kalıcı kurmaz; iki yol var:

- **Listelenmemiş (önerilen başlangıç):** AMO'da geliştirici hesabı (ücretsiz) → Tools → Manage API Keys →
  depoya `AMO_API_KEY` (JWT issuer) ve `AMO_API_SECRET` (JWT secret) sırlarını ekle. Bundan sonra her `v*`
  etiketinde CI `web-ext sign --channel unlisted` ile imzalı `.xpi` üretip release'e ekler. Aynı sürüm AMO'ya
  iki kez yüklenemez; etiketi yeniden basmadan önce `manifest.json` → `version`'ı artır.
- **Listelenmiş:** zip'i AMO'ya elle yükle; inceleme sonrası mağazada görünür. Metinler: [STORE-LISTING.md](STORE-LISTING.md).

Eklenti kimliği her iki yolda da `fluxer@fluxer-download-manager` kalır (`Protocol.AllowedFirefoxIds`), yani
uygulama tarafında değişiklik gerekmez.

## 3. Sürüm ve kanallar

- **Otomatik sürüm (varsayılan):** `master` dalına yapılan her merge (yalnızca `site/` değişiklikleri hariç) CI tarafından otomatik olarak yeni bir GitHub Release oluşturur. Son kararlı `vX.Y.Z` etiketinden yama sürümü otomatik artırılır (`v1.0.1` → `v1.0.2` …), eklenti manifest sürümü eşlenir ve kurulu kopyalar Velopack akışından güncellenir.
- **Minor / Major sürüm artırma:** PR içinde `Directory.Build.props` → `<Version>` değerini son etiketten büyük yaparsan (ör. `1.1.0`), merge edildiğinde CI otomatik o sürümle (`v1.1.0`) yayınlar.
- **Elle etiket / beta:** `git tag v1.1.0-beta.1 && git push origin v1.1.0-beta.1` gibi tire içeren etiketler GitHub'da **pre-release** olur; yalnızca Ayarlar → Gelişmiş → "Beta sürümler" açık olan kopyalar alır.
- Eklenti sürümü (`extension/public/manifest.json` → `version`) her sürümde CI tarafından uygulama sürümüyle eşlenir; açılır pencere major.minor farkı olursa hangi tarafın güncellenmesi gerektiğini söyler.
