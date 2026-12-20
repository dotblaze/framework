# Rencana pengembangan DotBlaze

**Rekomendasi awal** — Fokuskan rilis percobaan pertama pada pengelolaan hak akses dan riwayat perubahan. Targetnya sederhana. Admin memberi izin edit dalam satu workspace, editor mengubah satu post, pemeriksa melihat perubahannya, lalu admin mencabut izin. Tab editor yang masih terbuka tidak boleh menyimpan perubahan berikutnya.

Rencana ini memetakan 54 inisiatif berdasarkan checkout `ba759e6`. Semua fase, nama package, estimasi dan API baru masih usulan. [Roadmap publik](../docs/roadmap.md) dan [direktori package](../docs/package-directory.md) tetap memuat status yang didokumentasikan proyek. Tidak ada tanggal rilis atau alokasi tim yang diasumsikan sudah disepakati.

| Dokumen | Isi | Mulai dari |
|---|---|---|
| [01 · Package baru](01-package.md) | 18 package opsional | Permission dan ActivityLog |
| [02 · Panel](02-panel.md) | 14 fitur untuk operator dan pengguna | Global Search, pengelolaan role dan riwayat |
| [03 · Core dan tooling](03-core.md) | 14 perubahan framework, CLI dan frontend | Routing, prompt dan diagnosis proyek |
| [04 · Pembeda](04-pembeda.md) | 8 package yang perlu divalidasi lewat kasus bisnis | Workflow, Document dan Report |
| [05 · Implementasi fase pertama](05-fase-pertama.md) | Urutan PR, desain data, pengujian dan rilis | Mulai dari PR 01 |
| [06 · Hasil fase kedua](06-fase-kedua.md) | Sepuluh implementasi, verifikasi dan batas dukungan | [Coba workspace](../docs/workspaces.md) |
| [07 · Implementasi awal F3–F6](07-fase-3-6.md) | Cakupan dan batas tiap inisiatif serta bukti uji | [Coba alur dokumen](../docs/operations.md) |
| [08 · Fase 7–10 dan kandidat 1.5.0](08-fase-7-10.md) | Fitur, matriks tes, batas verifikasi dan status rilis | [Panduan operasi](../docs/operations.md) |

**Pembaruan F1.** Lima inisiatif pertama sudah diimplementasikan secara lokal. [Hasil pengujian dan batas dukungan](05-fase-pertama.md#hasil-pelaksanaan) mencatat keputusan aktual. Estimasi dan daftar di bawah mempertahankan rancangan awal.

**Pembaruan F2.** [Sepuluh inisiatif F2](06-fase-kedua.md) sudah diimplementasikan secara lokal. Total F1 dan F2 mencakup 15 inisiatif.

**Pembaruan F3–F6.** Sebanyak 39 inisiatif berikutnya memiliki [implementasi awal dan catatan verifikasi](07-fase-3-6.md). Sebagian masih berupa prototipe. Target demonstrasi dan kriteria rilis awal di bawah tetap menjadi acuan.

## Cara memilih pekerjaan berikutnya

1. **Dahulukan kebutuhan yang dipakai bersama.** Role dan audit dapat mendukung berbagai aplikasi meskipun belum memakai Panel. Integrasi Panel menjadi pengujian pertama untuk kedua package.
2. **Gunakan satu contoh sampai selesai.** Kerjakan alur dari aplikasi konsumen, penyimpanan, Policy hingga pengujian kegagalan. Tunda penambahan driver kedua sampai kontrak driver pertama terbukti dapat diuji.
3. **Pilih jalur sesuai aplikasi pengguna.** Untuk ERP, lanjutkan ke D01 → A06 → D02. Untuk SaaS, pilih P04 → A04 serta C08 → P11 → P12. Untuk aplikasi API, pilih C06 dan C07 → P07. Setiap jalur dapat dirilis terpisah setelah dependensi terkait siap.
4. **Evaluasi setiap akhir fase.** Catat aplikasi pemakai, kasus yang belum terlayani, waktu aktual dan biaya perawatan. Hentikan atau kecilkan eksperimen yang belum memiliki contoh pengguna. Hindari menjalankan dua inisiatif besar sekaligus jika hanya ada satu pengembang.

## Urutan pengiriman

Fase menunjukkan urutan prioritas yang disarankan. Inisiatif independen boleh maju lebih awal. Urutan di bawah menunjukkan dependensi pekerjaan di dalam fase dan hasil yang perlu diperagakan sebelum memperluas cakupan.

### F1 · Hak akses dan riwayat

Mulai dengan P01 dan P02. A03 membaca P02. A02 menggabungkan P01 dan P02. A01 dapat berjalan sendiri dan memakai query database.

**Target demonstrasi.** Jalankan skenario editor di atas pada dua workspace. Pasang P01 atau P02 secara terpisah pada aplikasi tanpa Panel. Uji akses lewat URL langsung serta aksi Live.

[P01 Permission](01-package.md#p01) · [P02 ActivityLog](01-package.md#p02) · [A01 Global Search](02-panel.md#a01) · [A02 Role & Permission Manager](02-panel.md#a02) · [A03 Activity Timeline](02-panel.md#a03)

### F2 · Workspace dan pengalaman pengembang

P04 dimulai dengan percobaan isolasi worker, baru A04. P03, P05 dan A05 dapat berjalan terpisah. Kerjakan C01 dan C02 dengan fixture routing bersama. C03 mendahului C04. C05 berdiri sendiri.

**Target demonstrasi.** Satu akun dapat berganti workspace tanpa mencampur akses, preferensi atau job. Proyek baru bisa didiagnosis di terminal lokal serta CI tanpa interaksi.

[P03 Settings](01-package.md#p03) · [P04 Tenancy](01-package.md#p04) · [P05 Health](01-package.md#p05) · [A04 Team Management](02-panel.md#a04) · [A05 Saved Filters](02-panel.md#a05) · [C01 Route model binding lewat slug](03-core.md#c01) · [C02 Route.Redirect, Route.View dan fallback](03-core.md#c02) · [C03 Prompt interaktif](03-core.md#c03) · [C04 Tabel dan progress bar CLI](03-core.md#c04) · [C05 dotblaze doctor](03-core.md#c05)

### F3 · API, data dan persetujuan

Selesaikan C06 dan C07 sebelum P07. C08 menjadi dasar retry pada F4. Urutkan D01 → A06. P06, P08, P09 dan P10 bisa dipilih per kebutuhan implementasi.

**Target demonstrasi.** Contoh pengajuan dengan lampiran memiliki spesifikasi API tervalidasi, hanya dapat disetujui sekali dan menghasilkan laporan unduhan yang terotorisasi.

[P06 Scout](01-package.md#p06) · [P07 OpenApi](01-package.md#p07) · [P08 MediaLibrary](01-package.md#p08) · [P09 Excel](01-package.md#p09) · [P10 Pdf](01-package.md#p10) · [A06 Approval Workflow](02-panel.md#a06) · [C06 API resource dan collection](03-core.md#c06) · [C07 API versioning](03-core.md#c07) · [C08 Idempotency middleware](03-core.md#c08) · [D01 Workflow](04-pembeda.md#d01)

### F4 · Operasi bisnis dan SaaS

P11 mendahului P12. Uji pemulihan P14 secara terpisah. D02 memakai revisi file dan workflow. D03 memakai adapter ekspor. P13, P15, A07–A09, C09 dan D07 tidak perlu menunggu billing.

**Target demonstrasi.** Peragakan dua alur terpisah. Event pembayaran berulang tidak menggandakan efek bisnis. Dokumen berversi yang disetujui menghasilkan laporan dengan total konsisten.

[P11 Webhook](01-package.md#p11) · [P12 Cashier](01-package.md#p12) · [P13 Pennant](01-package.md#p13) · [P14 Backup](01-package.md#p14) · [P15 Impersonate](01-package.md#p15) · [A07 Kanban Board](02-panel.md#a07) · [A08 Tree View](02-panel.md#a08) · [A09 Dashboard Builder](02-panel.md#a09) · [C09 dotblaze ui layout dan ui theme](03-core.md#c09) · [D02 Document](04-pembeda.md#d02) · [D03 Report](04-pembeda.md#d03) · [D07 LocalizationManager](04-pembeda.md#d07)

### F5 · Alat visual dan situs publik

Mulai dari dataset D03 untuk A11 dan A12, serta C09 untuk A13. Pilih satu eksperimen besar dari A10, C10 atau D04–D06 dan ukur hasilnya. P17, P18, A14 dan C14 bisa dirilis mandiri.

**Target demonstrasi.** Operator menyusun satu laporan tanpa menulis kode dan mendapat hasil sesuai haknya. Untuk eksperimen visual, catat waktu penyelesaian tugas dan kesalahan pengguna dibanding alur yang sudah ada.

[P17 Sitemap](01-package.md#p17) · [P18 SEO](01-package.md#p18) · [A10 Gantt Chart](02-panel.md#a10) · [A11 Pivot Table](02-panel.md#a11) · [A12 Report Builder](02-panel.md#a12) · [A13 Theme Builder](02-panel.md#a13) · [A14 Plugin Manager](02-panel.md#a14) · [C10 Ekstensi editor Blade dan Live](03-core.md#c10) · [C14 Playground komponen Blade](03-core.md#c14) · [D04 Automation](04-pembeda.md#d04) · [D05 FormBuilder](04-pembeda.md#d05) · [D06 DataGrid](04-pembeda.md#d06)

### F6 · Integrasi lanjutan

Validasi kebutuhan klien pihak ketiga untuk P16. Kerjakan C11 sebelum C12. C13 bisa diuji pada aplikasi Blade biasa. Mulai D08 dengan satu resource baca-saja.

**Target demonstrasi.** Pertahankan aplikasi Blade default. Tunjukkan bahwa integrasi terpilih lolos tes isolasi pengguna dan sesi serta dapat dinonaktifkan tanpa memutus aplikasi lama.

[P16 Passport](01-package.md#p16) · [C11 Adapter halaman bergaya Inertia](03-core.md#c11) · [C12 Starter kit SPA Vue dan React](03-core.md#c12) · [C13 PWA dan mode offline](03-core.md#c13) · [D08 AI.Panel](04-pembeda.md#d08)

<a name="estimasi"></a>

## Estimasi dan kapasitas

Perkiraan kasar dalam hari kerja satu pengembang yang mengenal repositori. Ukuran mencakup implementasi, pengujian, contoh, dokumentasi dan pemeriksaan integrasi untuk versi awal. Waktu tunggu review, persetujuan provider dan perbaikan di luar lingkup belum dihitung. Kalibrasi ulang setelah dua PR pertama.

| Ukuran | Usaha | Keputusan |
|---|---|---|
| S | 2–4 hari | Satu perubahan kecil dengan batas jelas |
| M | 5–10 hari | Satu fitur terintegrasi dengan pengujian lintas lapisan |
| L | 11–20 hari | Pecah menjadi beberapa PR yang bisa diverifikasi terpisah |
| XL | 3–5 hari untuk studi awal saja | Hasilkan prototipe, daftar risiko, estimasi implementasi baru dan keputusan lanjut atau tunda |

**F1 penuh** berisi tiga L dan dua M, sekitar 43–80 hari-orang. Bila kapasitas efektif satu pengembang empat hari per minggu, gunakan kisaran 11–20 minggu untuk perencanaan awal. **Rilis percobaan lebih kecil** dapat berhenti sesudah P01 dan P02 beserta pengujian konsumen, sekitar 22–40 hari-orang. Jangan menjumlahkan ukuran XL sebagai estimasi implementasi. Fase berikutnya perlu dinilai ulang setelah pemakaian pertama.

## Prinsip teknis lintas fase

- **Core dan package.** Pertahankan core ringan. Gunakan provider, discovery, konfigurasi dan migration sesuai [kontrak package](../docs/packages.md). Pemakai dapat memasang layanan domain tanpa Panel. Integrasi Panel memakai plugin opsional.
- **Batas akses.** Periksa ulang hak pada server saat membaca, memutasi, mengekspor atau menjalankan job. Sertakan tenant dalam lookup, kunci cache dan metadata audit. Raw query, indeks luar dan penyimpanan file memerlukan pembatasnya sendiri.
- **Konsistensi.** Tulis perubahan dan audit wajib dalam transaksi database yang sama. Untuk pengiriman yang wajib sampai, simpan pekerjaan tertunda secara persisten dalam transaksi lalu proses dengan worker yang tahan retry. Callback setelah commit saja masih menyisakan risiko proses berhenti.
- **Kompatibilitas.** Pertahankan perilaku aplikasi yang tidak memasang fitur. Validasi lisensi, platform target dan distribusi dependensi baru sebelum mengikat API publik. Ikuti versi dalam [properti build](../src/Directory.Build.props). Pada baseline, nilainya 1.5.0 sementara [panduan kompatibilitas](../docs/package-compatibility.md) masih menyebut 1.1.x. Selaraskan informasi versi sebelum merilis package baru.
- **Biaya pemeliharaan.** Catat pemilik, versi skema, jalur upgrade, cara menonaktifkan fitur dan batas dukungan driver. Gunakan adapter kecil untuk komponen yang tergantung vendor.

## Kriteria selesai untuk tiap inisiatif

- [ ] Catat pengguna sasaran, contoh pemakaian, API yang diusulkan, batas cakupan dan keputusan desain yang berisiko.
- [ ] Sediakan contoh minimal dengan hasil sukses dan gagal. Tambahkan skenario SampleApp bila ada integrasi HTTP, Live atau Panel.
- [ ] Uji unit dan integrasi yang relevan. Untuk penyimpanan, jalankan SQLite dan matriks driver yang diklaim didukung. Untuk UI, uji browser, keyboard dan layar kecil. Catat tes yang dilewati.
- [ ] Uji instalasi package hasil pack di proyek baru, upgrade data lama dan penonaktifan fitur. Periksa aplikasi tanpa package terkait tetap dapat dibangun.
- [ ] Catat ukuran fixture, jumlah query, waktu respons dan konsumsi memori untuk pencarian, grid, laporan atau pekerjaan massal. Bandingkan dengan baseline pada lingkungan yang sama.
- [ ] Lengkapi dokumentasi, contoh, catatan perubahan, potensi kegagalan dan langkah pemulihan. Perbarui roadmap publik serta direktori package hanya setelah status aktual berubah.

Saat memulai item, catat ID, penanggung jawab, dependensi yang selesai, PR, bukti uji dan keputusan rilis. Status awal seluruh item adalah usulan.
