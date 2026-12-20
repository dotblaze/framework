# Pekerjaan lanjutan DotBlaze

Dokumen 02 sampai 04 menyimpan rancangan dan kriteria penerimaan awal. Lihat [direktori paket](../docs/package-directory.md) dan [panduan operasi](../docs/operations.md) untuk API yang sudah tersedia. Laporan fase 1 sampai 10 tersedia melalui riwayat Git.

- [Panel](02-panel.md)
- [Core dan tooling](03-core.md)
- [Integrasi bisnis](04-pembeda.md)

## Pekerjaan terbuka

- **F11** Uji beban lintas database. Perbandingan revisi pada panel saat ini terbatas pada halaman yang tampil.
- **F12** Adaptor Kanban untuk resource umum, pemuatan cabang pohon dari database, editor alur bercabang, konektor dependensi Gantt, pengelolaan plugin, serta endpoint terotorisasi untuk grid dan formulir.
- **F13** Uji pemulihan di penyimpanan cloud. Lengkapi laporan streaming terjadwal, antarmuka pengelola media, terjemahan multikunci dan pengujian asisten dengan provider eksternal.
- **F14** Integrasikan pustaka bisnis dengan aplikasi pengguna. Pengiriman notifikasi mention, broadcast, geocoder eksternal dan pembukuan transaksi berulang membutuhkan implementasi host.
- **F15** Uji perangkat PWA, VS Code, isolasi sesi, audit akses menyeluruh dan matriks lengkap setiap driver. Pemilik repositori mengendalikan publikasi lewat tag GitHub Actions.

<a id="estimasi"></a>

## Estimasi dan kapasitas

Perkiraan kasar dalam hari kerja satu pengembang yang mengenal repositori. Ukuran mencakup implementasi, pengujian, contoh, dokumentasi dan pemeriksaan integrasi untuk versi awal. Waktu tunggu review, persetujuan provider dan perbaikan di luar lingkup belum dihitung. Kalibrasi ulang setelah dua PR pertama.

| Ukuran | Usaha | Keputusan |
|---|---|---|
| S | 2–4 hari | Satu perubahan kecil dengan batas jelas |
| M | 5–10 hari | Satu fitur terintegrasi dengan pengujian lintas lapisan |
| L | 11–20 hari | Pecah menjadi beberapa PR yang bisa diverifikasi terpisah |
| XL | 3–5 hari untuk studi awal saja | Hasilkan prototipe, daftar risiko, estimasi implementasi baru dan keputusan lanjut atau tunda |

Jangan menjumlahkan ukuran XL sebagai estimasi implementasi. Fase berikutnya perlu dinilai ulang setelah pemakaian pertama.

## Prinsip teknis lintas fase

- **Core dan package.** Pertahankan core ringan. Gunakan provider, discovery, konfigurasi dan migration sesuai [kontrak package](../docs/packages.md). Pemakai dapat memasang layanan domain tanpa Panel. Integrasi Panel memakai plugin opsional.
- **Batas akses.** Periksa ulang hak pada server saat membaca, memutasi, mengekspor atau menjalankan job. Sertakan tenant dalam lookup, kunci cache dan metadata audit. Raw query, indeks luar dan penyimpanan file memerlukan pembatasnya sendiri.
- **Konsistensi.** Tulis perubahan dan audit wajib dalam transaksi database yang sama. Untuk pengiriman yang wajib sampai, simpan pekerjaan tertunda secara persisten dalam transaksi lalu proses dengan worker yang tahan retry. Callback setelah commit saja masih menyisakan risiko proses berhenti.
- **Kompatibilitas.** Ikuti versi dalam [properti build](../src/Directory.Build.props) dan [panduan kompatibilitas](../docs/package-compatibility.md).
- **Biaya pemeliharaan.** Catat pemilik, versi skema, jalur upgrade, cara menonaktifkan fitur dan batas dukungan driver. Gunakan adapter kecil untuk komponen yang tergantung vendor.

## Kriteria selesai untuk tiap inisiatif

- [ ] Catat pengguna sasaran, contoh pemakaian, API yang diusulkan, batas cakupan dan keputusan desain yang berisiko.
- [ ] Sediakan contoh minimal dengan hasil sukses dan gagal. Tambahkan skenario SampleApp bila ada integrasi HTTP, Live atau Panel.
- [ ] Uji unit dan integrasi yang relevan. Untuk penyimpanan, jalankan SQLite dan matriks driver yang diklaim didukung. Untuk UI, uji browser, keyboard dan layar kecil. Catat tes yang dilewati.
- [ ] Uji instalasi package hasil pack di proyek baru, upgrade data lama dan penonaktifan fitur. Periksa aplikasi tanpa package terkait tetap dapat dibangun.
- [ ] Catat ukuran fixture, jumlah query, waktu respons dan konsumsi memori untuk pencarian, grid, laporan atau pekerjaan massal. Bandingkan dengan baseline pada lingkungan yang sama.
- [ ] Lengkapi dokumentasi, contoh, catatan perubahan, potensi kegagalan dan langkah pemulihan. Perbarui roadmap publik serta direktori package hanya setelah status aktual berubah.

Saat memulai item, catat ID, penanggung jawab, dependensi yang selesai, PR, bukti uji dan keputusan rilis. Status awal seluruh item adalah usulan.
