# Package baru

[Kembali ke rencana utama](README.md) · [Arti fase dan ukuran](README.md#estimasi) · [Rincian fase pertama](05-fase-pertama.md)

**Status usulan.** Semua nama, API, batas versi awal dan skenario uji di bawah merupakan target pengembangan.

Prioritaskan package yang bisa dipasang sendiri. Untuk integrasi Panel, gunakan plugin di assembly terpisah bila perlu agar aplikasi API atau CLI tidak menarik dependensi UI. Ikuti [panduan package](../docs/packages.md) dan [kontrak kompatibilitas](../docs/package-compatibility.md).

Paket yang menyimpan data harus mendokumentasikan nama tabel, indeks unik, aturan penghapusan, koneksi dan batas transaksi. Pakai identitas tenant eksplisit sebelum P04 tersedia. Untuk integrasi eksternal, mulai dengan kontrak kecil, fake deterministik dan satu driver nyata. Pisahkan hasil tes fake dari hasil sandbox.

Ada irisan dengan [transfer Panel](../docs/panel.md#import-and-export) dan [widget media](../docs/panel-widgets-media-widgets.md). Pertahankan perilaku aplikasi lama saat mengekstrak fungsi bersama. Uji instalasi terpisah dan bersamaan sebelum memindahkan pemakai Panel ke implementasi yang sama.

| ID | Inisiatif | Fase | Ukuran |
|---|---|---|---|
| [P01](#p01) | DotBlaze.Permission | F1 | L |
| [P02](#p02) | DotBlaze.ActivityLog | F1 | L |
| [P03](#p03) | DotBlaze.Settings | F2 | M |
| [P04](#p04) | DotBlaze.Tenancy | F2 | XL |
| [P05](#p05) | DotBlaze.Health | F2 | M |
| [P06](#p06) | DotBlaze.Scout | F3 | L |
| [P07](#p07) | DotBlaze.OpenApi | F3 | L |
| [P08](#p08) | DotBlaze.MediaLibrary | F3 | L |
| [P09](#p09) | DotBlaze.Excel | F3 | L |
| [P10](#p10) | DotBlaze.Pdf | F3 | L |
| [P11](#p11) | DotBlaze.Webhook | F4 | L |
| [P12](#p12) | DotBlaze.Cashier | F4 | XL |
| [P13](#p13) | DotBlaze.Pennant | F4 | M |
| [P14](#p14) | DotBlaze.Backup | F4 | XL |
| [P15](#p15) | DotBlaze.Impersonate | F4 | M |
| [P16](#p16) | DotBlaze.Passport | F6 | XL |
| [P17](#p17) | DotBlaze.Sitemap | F5 | S |
| [P18](#p18) | DotBlaze.SEO | F5 | S |

<a name="p01"></a>

## P01 · DotBlaze.Permission

**F1 · L** — Bertumpu pada Gate, Policy, IAuthenticatable.

- **Versi awal.** Simpan role, izin, relasi role–izin dan role–pengguna per lingkup. Sediakan pemberian, pencabutan, sinkronisasi dan pemeriksaan asinkron. Daftarkan ability secara eksplisit.
- **Uji penerimaan.** Editor dapat mengubah tulisannya sendiri. Akses ke tulisan orang lain tetap ditolak. Setelah role dicabut, permintaan berikutnya ditolak di HTTP dan Live.
- **Ditunda.** Wildcard, hierarki, izin langsung dan cache lintas proses.

<a name="p02"></a>

## P02 · DotBlaze.ActivityLog

**F1 · L** — Bertumpu pada Event model, transaksi DB, Context.

- **Versi awal.** Catat aksi manual dan perubahan model yang dipilih. Simpan pelaku, lingkup, subjek, waktu UTC, ID korelasi, serta nilai lama dan baru dari daftar kolom yang diizinkan. Tambahkan perintah retensi dengan pratinjau.
- **Uji penerimaan.** Dua perubahan dalam satu transaksi menghasilkan dua entri yang tepat. Rollback menghasilkan nol. Password, token dan rahasia 2FA tidak pernah masuk payload.
- **Ditunda.** Arsip eksternal, audit SQL mentah dan pelacakan semua model secara otomatis.

<a name="p03"></a>

## P03 · DotBlaze.Settings

**F2 · M** — Bertumpu pada Provider, cache, validasi.

- **Versi awal.** Definisikan kunci bertipe, nilai bawaan dan aturan validasi. Simpan penggantian nilai per aplikasi atau tenant. Sediakan reset, nomor revisi dan invalidasi setelah commit.
- **Uji penerimaan.** Dua tenant bisa memakai kunci yang sama. Pembaruan dengan revisi lama ditolak. Reset kembali ke nilai bawaan dan rollback mempertahankan nilai lama.
- **Ditunda.** Penyimpanan rahasia dan penyuntingan file konfigurasi.

<a name="p04"></a>

## P04 · DotBlaze.Tenancy

**F2 · XL** — Bertumpu pada Scope model, konteks request dan worker, adapter Panel.

- **Versi awal.** Mulai dari satu database dengan kolom tenant. Resolusi lewat URL dan pemeriksaan keanggotaan mendahului binding. Bawa identitas ke job, pisahkan cache dan storage, lalu bersihkan konteks di akhir eksekusi.
- **Uji penerimaan.** Dua job tenant berbeda berjalan berurutan pada worker yang sama tanpa kebocoran. Akses lintas tenant lewat URL, binding dan cache ditolak. Operasi yang wajib bertenant gagal saat konteks kosong.
- **Ditunda.** Database per tenant, migrasi massal dan domain khusus. SQL mentah tetap perlu pembatas eksplisit.

<a name="p05"></a>

## P05 · DotBlaze.Health

**F2 · M** — Bertumpu pada Routing, DB, cache dan queue.

- **Versi awal.** Pisahkan pemeriksaan proses hidup dari kesiapan menerima trafik. Tetapkan batas waktu tiap pemeriksaan dan izinkan aplikasi menambah pemeriksaan storage dan detak worker.
- **Uji penerimaan.** Saat database wajib tidak terjangkau, kesiapan mengembalikan 503 dan pemeriksaan proses tetap berhasil. Detail koneksi hanya tersedia bagi operator berizin.
- **Ditunda.** Dashboard historis dan pengiriman peringatan.

<a name="p06"></a>

## P06 · DotBlaze.Scout

**F3 · L** — Bertumpu pada Event model, queue dan query berlingkup.

- **Versi awal.** Tentukan dokumen indeks, filter tenant, sinkronisasi setelah commit, impor ulang bertahap dan penghapusan. Uji dengan driver memori dan satu adapter Meilisearch. Muat ulang hasil melalui query aplikasi sebelum ditampilkan.
- **Uji penerimaan.** Pembaruan yang dibatalkan tidak terindeks. Job berulang tidak menggandakan hasil. Dokumen lama yang sudah tak boleh dibaca juga tidak membocorkan judul, jumlah atau cuplikan.
- **Ditunda.** Typesense, pencarian semantik dan pergantian indeks tanpa jeda.

<a name="p07"></a>

## P07 · DotBlaze.OpenApi

**F3 · L** — Bertumpu pada [C06](03-core.md#c06), [C07](03-core.md#c07), metadata routing dan FormRequest.

- **Versi awal.** Hasilkan spesifikasi JSON melalui CLI dari route API yang dipilih. Petakan parameter, request, respons, autentikasi dan kesalahan. Sediakan anotasi pengganti untuk aturan dinamis.
- **Uji penerimaan.** Validasi spesifikasi dan bandingkan dengan respons nyata SampleApp untuk 200, 401, 403 dan 422. Aturan yang tak bisa diinferensi menghasilkan peringatan dengan nama route.
- **Ditunda.** Pembuatan SDK dan editor visual.

<a name="p08"></a>

## P08 · DotBlaze.MediaLibrary

**F3 · L** — Bertumpu pada Storage, Image, queue, komponen Media.

- **Versi awal.** Hubungkan file ke model dan koleksi. Simpan metadata, urutan, visibilitas serta status thumbnail. Jalankan konversi setelah commit dan bersihkan file yatim dengan masa tenggang.
- **Uji penerimaan.** Unggah gambar privat, ulangi job konversi dan hapus induknya. Hanya satu thumbnail aktif, pengguna lain tak bisa mengunduh, file yang masih direferensikan tetap ada.
- **Ditunda.** Transcoding video, CDN khusus dan deduplikasi lintas tenant.

<a name="p09"></a>

## P09 · DotBlaze.Excel

**F3 · L** — Bertumpu pada Transfer Panel, queue, Storage.

- **Versi awal.** Ekstrak penulis CSV/XLSX dan pembaca CSV agar dapat dipakai tanpa Panel. Tambahkan pembaca XLSX dengan batas ukuran, pemetaan kolom, validasi per baris dan laporan kegagalan.
- **Uji penerimaan.** File yang sama memberi hasil setara lewat CLI dan Panel. Sel mirip formula tetap literal. Baris gagal dapat dicoba ulang tanpa mengulang baris sukses. Uji batas ukuran hasil ekstraksi.
- **Ditunda.** Makro, evaluasi formula, pivot native dan editor workbook.

<a name="p10"></a>

## P10 · DotBlaze.Pdf

**F3 · L** — Bertumpu pada Blade, Storage dan queue.

- **Versi awal.** Pilih satu mesin render melalui uji lisensi, instalasi dan font. Render template tepercaya ke stream, unduhan atau storage dengan ukuran halaman, margin serta batas waktu.
- **Uji penerimaan.** Invoice multipagina dengan teks Indonesia dan nominal rupiah memiliki jumlah halaman serta teks yang diharapkan. Akses jaringan dan file lokal di luar aset terdaftar ditolak.
- **Ditunda.** Penandatanganan digital dan penyuntingan PDF.

<a name="p11"></a>

## P11 · DotBlaze.Webhook

**F4 · L** — Bertumpu pada [C08](03-core.md#c08), HTTP client, queue, penyimpanan persisten.

- **Versi awal.** Sediakan kotak masuk dengan verifikasi provider dan deduplikasi event. Simpan pengiriman keluar dalam transaksi bisnis, kirim dengan retry terbatas dan tampilkan riwayat serta aksi kirim ulang.
- **Uji penerimaan.** Event masuk yang sama dua kali diproses satu kali. Simulasikan timeout, 500, sukses dan replay. Batasi tujuan keluar ke endpoint yang disetujui, termasuk saat redirect.
- **Ditunda.** Marketplace konektor dan editor transformasi payload.

<a name="p12"></a>

## P12 · DotBlaze.Cashier

**F4 · XL** — Bertumpu pada [P11](01-package.md#p11), [C08](03-core.md#c08), model pelanggan.

- **Versi awal.** Bangun satu adapter pembayaran setelah memilih pasar dan provider. Cakup checkout sandbox, langganan, perpanjangan, pembatalan, status invoice dan rekonsiliasi. Simpan referensi provider dan nominal dalam satuan terkecil.
- **Uji penerimaan.** Uji event terlambat, duplikat, gagal bayar dan pembatalan. Akses layanan mengikuti status terverifikasi. Rekonsiliasi memperbaiki event yang terlewat tanpa tagihan kedua.
- **Ditunda.** Provider kedua, kalkulasi pajak, proration dan marketplace.

<a name="p13"></a>

## P13 · DotBlaze.Pennant

**F4 · M** — Bertumpu pada Cache dan penyimpanan keputusan.

- **Versi awal.** Definisikan flag bertipe boolean, target pengguna atau tenant, persentase bertahap yang stabil, override dan fake untuk pengujian. Catat perubahan konfigurasi.
- **Uji penerimaan.** Pengguna mendapat keputusan konsisten lintas worker. Mematikan flag berlaku pada request berikutnya. Flag aktif tetap tunduk pada Policy.
- **Ditunda.** Eksperimen statistik dan segmentasi visual.

<a name="p14"></a>

## P14 · DotBlaze.Backup

**F4 · XL** — Bertumpu pada Scheduler, Storage, [P05](01-package.md#p05).

- **Versi awal.** Mulai dengan satu driver database dan satu disk. Buat snapshot konsisten, manifest, pemeriksaan integritas, retensi dan perintah pemulihan ke target kosong yang terpisah.
- **Uji penerimaan.** Pulihkan fixture ke lingkungan terisolasi dan bandingkan row serta file. Tolak arsip rusak dan target terisi. Simulasi kegagalan unggah tidak menghapus salinan baik terakhir.
- **Ditunda.** Pemulihan titik waktu, semua driver dan pemulihan otomatis ke produksi.

<a name="p15"></a>

## P15 · DotBlaze.Impersonate

**F4 · M** — Bertumpu pada [P01](01-package.md#p01), [P02](01-package.md#p02), session dan autentikasi ulang.

- **Versi awal.** Batasi ke operator berizin, target yang disetujui dan durasi pendek. Minta alasan, tampilkan banner, rotasi sesi dan simpan pelaku asli serta efektif. Blokir tindakan sensitif selama sesi.
- **Uji penerimaan.** Uji berhenti, kedaluwarsa, pencabutan hak dan target yang lebih tinggi. Tolak sesi bertingkat. Audit awal dan akhir dapat ditelusuri ke operator asli.
- **Ditunda.** Akses lintas tenant dan impersonasi token API.

<a name="p16"></a>

## P16 · DotBlaze.Passport

**F6 · XL** — Bertumpu pada Auth, consent dan integrasi server OAuth yang dipelihara.

- **Versi awal.** Validasi kebutuhan klien pihak ketiga. Integrasikan pustaka server yang sudah ada untuk authorization code dengan PKCE, registrasi klien, scope, consent serta pencabutan. Pisahkan jalur token personal.
- **Uji penerimaan.** Klien contoh menyelesaikan alur izin. Redirect tidak terdaftar, scope berlebih, kode terpakai dan token dicabut ditolak. Jalankan pengujian interoperabilitas sebelum rilis.
- **Ditunda.** Federasi identitas, OIDC penuh dan implementasi protokol sendiri.

<a name="p17"></a>

## P17 · DotBlaze.Sitemap

**F5 · S** — Bertumpu pada URL, query bertahap, scheduler.

- **Versi awal.** Kumpulkan URL publik dari penyedia terdaftar, hasilkan XML bertahap, pecah menjadi beberapa file dan ganti indeks secara atomik.
- **Uji penerimaan.** Parser XML membaca URL berkarakter khusus. Halaman privat dan draft tidak muncul. Kegagalan regenerasi mempertahankan indeks lama.
- **Ditunda.** Indeks gambar dan video.

<a name="p18"></a>

## P18 · DotBlaze.SEO

**F5 · S** — Bertumpu pada Blade, URL, layout.

- **Versi awal.** Sediakan metadata per halaman, nilai bawaan situs, canonical URL, Open Graph dan JSON-LD bertipe melalui komponen Blade.
- **Uji penerimaan.** Uji render dua halaman berturut-turut. Metadata tidak bocor, canonical hanya satu, kutipan dan karakter HTML tetap aman di setiap konteks.
- **Ditunda.** Analisis ranking dan integrasi mesin pencari.
