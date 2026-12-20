# Package pembeda

[Kembali ke rencana utama](README.md) · [Arti fase dan ukuran](README.md#estimasi)

**Status usulan.** Semua nama, API, batas versi awal dan skenario uji di bawah merupakan target pengembangan.

Setiap eksperimen perlu satu aplikasi contoh, satu masalah yang terukur dan keputusan lanjut atau berhenti. Validasi aturan bisnis di layanan C# terlebih dahulu. Tambahkan editor visual setelah format data dan perilaku kegagalan stabil.

D01 menjawab apakah perubahan status diizinkan. D04 menjalankan efek lanjutan setelah perubahan sah. D03 memiliki definisi dataset dan mesin laporan, yang digunakan oleh [tabel pivot dan pembuat laporan](../docs/operations.md#run-the-editorial-example). D05 menghasilkan definisi form yang memakai renderer yang ada.

Untuk definisi yang tersimpan, tulis nomor versi, validasi saat dibuka dan sediakan jalur migrasi. Uji pembacaan versi sebelumnya, revisi bersamaan, pembatalan dan pemulihan. Gunakan [AI SDK](../docs/ai-sdk.md), [komponen](../docs/components.md) dan [queue](../docs/queues.md) tanpa mengharuskan semua aplikasi memasangnya.

| ID | Inisiatif | Fase | Ukuran |
|---|---|---|---|
| [D01](#d01) | DotBlaze.Workflow | F3 | L |
| [D02](#d02) | DotBlaze.Document | F4 | L |
| [D03](#d03) | DotBlaze.Report | F4 | L |
| [D04](#d04) | DotBlaze.Automation | F5 | XL |
| [D05](#d05) | DotBlaze.FormBuilder | F5 | XL |
| [D06](#d06) | DotBlaze.DataGrid | F5 | XL |
| [D07](#d07) | DotBlaze.LocalizationManager | F4 | L |
| [D08](#d08) | DotBlaze.AI.Panel | F6 | XL |

<a name="d01"></a>

## D01 · DotBlaze.Workflow

**F3 · L** — Bertumpu pada Gate, transaksi, event dan [ActivityLog](../docs/permissions-and-activity.md#activity) sebagai integrasi opsional.

- **Versi awal.** Definisikan state, transisi, syarat, versi dan riwayat di C#. Gunakan pembaruan bersyarat terhadap versi saat ini. Jalankan notifikasi setelah commit. Sediakan daftar transisi yang tersedia untuk UI.
- **Uji penerimaan.** Dokumen bergerak dari draft ke review lalu disetujui atau dikembalikan. Uji aksi terlarang, dua keputusan serentak dan rollback. Setiap keputusan sah memiliki satu riwayat.
- **Ditunda.** Editor visual, cabang paralel dan migrasi proses aktif.

<a name="d02"></a>

## D02 · DotBlaze.Document

**F4 · L** — Bertumpu pada [MediaLibrary](../src/DotBlaze.MediaLibrary), [D01](04-pembeda.md#d01), Policy.

- **Versi awal.** Simpan dokumen logis, revisi file yang tidak diubah, metadata dan penunjuk versi terbit. Persetujuan berlaku untuk satu revisi tertentu. Pemulihan membuat revisi baru.
- **Uji penerimaan.** Unggah revisi kedua saat versi pertama ditinjau. Persetujuan pertama tidak menerbitkan revisi kedua. Unduhan privat dan riwayat memeriksa izin tiap versi.
- **Ditunda.** OCR, tanda tangan digital dan penyuntingan bersama.

<a name="d03"></a>

## D03 · DotBlaze.Report

**F4 · L** — Bertumpu pada query terotorisasi, [ApiResource](../src/DotBlaze/Routing/Api.cs) bila memakai API, adapter [Excel](../src/DotBlaze.Excel) dan [Pdf](../src/DotBlaze.Pdf).

- **Versi awal.** Daftarkan dataset bertipe, parameter, kolom, pengelompokan dan agregat. Simpan definisi berversi. Pisahkan eksekusi query dari renderer HTML, XLSX dan PDF. Jalankan laporan besar lewat queue.
- **Uji penerimaan.** Fixture penjualan dua tenant memberi subtotal, pembulatan dan total yang sama di ketiga format. Uji pembatalan job, batas baris dan kedaluwarsa tautan unduh.
- **Ditunda.** Sumber data lintas database, SQL pengguna dan layout cetak bebas.

<a name="d04"></a>

## D04 · DotBlaze.Automation

**F5 · XL** — Bertumpu pada Event, queue, [ActivityLog](../docs/permissions-and-activity.md#activity), [Webhook](../src/DotBlaze.Webhook) untuk pengiriman eksternal.

- **Versi awal.** Bangun registry trigger, kondisi dan aksi bertipe. Mulai dari satu trigger dan rangkaian linear, lalu tambahkan editor visual, simulasi, versi terbit, batas pengulangan dan riwayat per langkah.
- **Uji penerimaan.** Saat dokumen disetujui, satu notifikasi dibuat. Retry tidak mengulangi langkah sukses. Siklus dihentikan dan simulasi tidak mengirim apa pun.
- **Ditunda.** Skrip pengguna, loop bebas dan percabangan paralel.

<a name="d05"></a>

## D05 · DotBlaze.FormBuilder

**F5 · XL** — Bertumpu pada Forms, Schemas dan renderer standalone.

- **Versi awal.** Simpan skema JSON berversi dengan field yang diizinkan, aturan server, kondisi tampil dan urutan. Buat editor drag-and-drop, pratinjau, publikasi dan simpan jawaban bersama ID versi.
- **Uji penerimaan.** Formulir lama tetap terbaca setelah perubahan skema. Field yang disembunyikan tidak menerima nilai buatan klien. Draft tidak mengubah form publik.
- **Ditunda.** Eksekusi kode, formula bebas dan kolaborasi real-time.

<a name="d06"></a>

## D06 · DotBlaze.DataGrid

**F5 · XL** — Bertumpu pada Tables, validasi, Policy dan Live.

- **Versi awal.** Uji virtualisasi pada dataset besar terlebih dahulu. Tambahkan navigasi keyboard, edit per sel, paste rentang, validasi batch dan konflik versi per baris. Rancang formula terbatas atas kolom numerik.
- **Uji penerimaan.** Pada fixture 10.000 baris jumlah elemen mengikuti viewport. Paste ke kolom terkunci ditolak. Edit bersamaan menampilkan konflik dan uji formula mendeteksi siklus.
- **Ditunda.** Kompatibilitas formula Excel penuh, macro dan kolaborasi simultan.

<a name="d07"></a>

## D07 · DotBlaze.LocalizationManager

**F4 · L** — Bertumpu pada Localization, cache dan [ActivityLog](../docs/permissions-and-activity.md#activity).

- **Versi awal.** Sinkronkan daftar kunci dari file bahasa, tandai terjemahan hilang dan sediakan override database melalui plugin Panel. Validasi placeholder, fallback locale dan publikasikan per revisi.
- **Uji penerimaan.** Perubahan bahasa Indonesia tidak mengubah locale lain. Placeholder hilang menghalangi publikasi. Reset mengembalikan teks dari file dan worker melihat revisi baru.
- **Ditunda.** Penerjemahan massal otomatis dan sinkronisasi layanan luar.

<a name="d08"></a>

## D08 · DotBlaze.AI.Panel

**F6 · XL** — Bertumpu pada AI SDK, [Permission](../docs/permissions-and-activity.md#permissions), [ActivityLog](../docs/permissions-and-activity.md#activity), [Tenancy](../docs/workspaces.md#tenancy) dan katalog aksi Panel.

- **Versi awal.** Mulai hanya dengan membaca. Cari melalui resource yang diizinkan dan rangkum data terbatas dengan tautan sumber. Tambahkan satu aksi draft dengan pratinjau, konfirmasi manusia dan otorisasi ulang sebelum eksekusi.
- **Uji penerimaan.** Dengan provider palsu, uji permintaan lintas tenant, instruksi yang tersisip dalam isi record, pencabutan izin setelah pratinjau dan kuota habis. Tidak ada mutasi tanpa konfirmasi atau kebocoran data ke log.
- **Ditunda.** SQL bebas, aksi destruktif dan eksekusi agen tanpa pengawasan.
