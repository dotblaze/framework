# Fitur DotBlaze.Panel

[Kembali ke rencana utama](README.md) · [Arti fase dan ukuran](README.md#estimasi)

**Status usulan.** Semua nama, API, batas versi awal dan skenario uji di bawah merupakan target pengembangan.

Pertahankan fungsi dasar di Panel. Bungkus integrasi layanan opsional menggunakan [IPlugin](../docs/panel-advanced-modular-architecture-ddd.md). Pakai [resource](../docs/panel-resources-overview.md), [komponen standalone](../docs/components.md) dan widget yang sudah ada sebagai titik awal.

Untuk setiap halaman, buat skenario kosong, memuat, berhasil, gagal dan akses dicabut saat tab terbuka. Periksa ulang scope tenant, Policy serta izin field di server untuk setiap aksi Live, ekspor dan job. Plugin menyimpan konfigurasi, sedangkan identitas request berada di konteks scoped.

Tambahkan uji keyboard, fokus setelah modal, layar kecil, tema terang/gelap dan pemulihan setelah request gagal. Jalankan tes browser pada SampleApp serta tes server yang mengirim nilai tanpa melewati UI.

| ID | Inisiatif | Fase | Ukuran |
|---|---|---|---|
| [A01](#a01) | Global Search | F1 | M |
| [A02](#a02) | Role & Permission Manager | F1 | L |
| [A03](#a03) | Activity Timeline | F1 | M |
| [A04](#a04) | Team Management | F2 | L |
| [A05](#a05) | Saved Filters | F2 | M |
| [A06](#a06) | Approval Workflow | F3 | L |
| [A07](#a07) | Kanban Board | F4 | L |
| [A08](#a08) | Tree View | F4 | L |
| [A09](#a09) | Dashboard Builder | F4 | L |
| [A10](#a10) | Gantt Chart | F5 | XL |
| [A11](#a11) | Pivot Table | F5 | L |
| [A12](#a12) | Report Builder | F5 | L |
| [A13](#a13) | Theme Builder | F5 | M |
| [A14](#a14) | Plugin Manager | F5 | M |

<a name="a01"></a>

## A01 · Global Search

**F1 · M** — Bertumpu pada Query resource, render hook topbar, Gate.

- **Versi awal.** Tambahkan pencarian dengan Ctrl/Cmd+K, navigasi keyboard, daftar resource yang ikut serta, batas hasil per resource dan tautan ke record. Mulai dengan query database. [Scout](../src/DotBlaze.Scout) bisa menjadi adapter berikutnya.
- **Uji penerimaan.** Pencarian saat dua tenant punya judul sama hanya mengembalikan record yang boleh dibuka. Hasil lama dibuang ketika respons datang tidak berurutan. Esc mengembalikan fokus.
- **Ditunda.** Indeks eksternal, riwayat pencarian dan perintah cepat.

<a name="a02"></a>

## A02 · Role & Permission Manager

**F1 · L** — Bertumpu pada [Permission](../docs/permissions-and-activity.md#permissions) dan [ActivityLog](../docs/permissions-and-activity.md#activity).

- **Versi awal.** Buat plugin untuk mengelola role, matriks izin dan assignment. Tampilkan perubahan sebelum simpan, lindungi administrator terakhir dan catat perubahan sebagai satu aksi audit.
- **Uji penerimaan.** Operator terbatas tidak bisa memberikan izin di luar kewenangannya, termasuk lewat aksi Live langsung. Dua edit bersamaan tidak menghapus admin terakhir. Pembatalan tidak mengubah data.
- **Ditunda.** Impor massal dan pewarisan role.

<a name="a03"></a>

## A03 · Activity Timeline

**F1 · M** — Bertumpu pada [ActivityLog](../docs/permissions-and-activity.md#activity), Infolists, Policy.

- **Versi awal.** Tambahkan panel riwayat pada halaman record. Kelompokkan per tanggal, tampilkan perbedaan kolom, filter pelaku dan jenis aksi, serta paginasi.
- **Uji penerimaan.** Pembaca perlu izin atas record dan riwayat. Kolom terbatas disaring juga pada respons Live. Riwayat tetap berurutan bila waktu sama.
- **Ditunda.** Pemulihan versi dan tampilan lintas semua resource.

<a name="a04"></a>

## A04 · Team Management

**F2 · L** — Bertumpu pada [Tenancy](../docs/workspaces.md#tenancy) dan [Permission](../docs/permissions-and-activity.md#permissions), notifikasi, tenant picker.

- **Versi awal.** Tambahkan tim, undangan sekali pakai, keanggotaan, pergantian pemilik dan keluar tim. Pertahankan mode workspace personal. Validasi ulang keanggotaan pada setiap mutasi.
- **Uji penerimaan.** Uji undangan salah penerima, kedaluwarsa dan dipakai ulang. Mantan anggota tidak bisa memakai tab lama. Pemilik terakhir harus memindahkan kepemilikan dahulu.
- **Ditunda.** Sinkronisasi direktori dan tagihan per kursi.

<a name="a05"></a>

## A05 · Saved Filters

**F2 · M** — Bertumpu pada State tabel, pengguna dan tenant.

- **Versi awal.** Simpan nama, versi skema, filter, sort dan pilihan kolom per pengguna, panel, tenant serta resource. Sediakan jadikan default, duplikasi dan reset. Validasi ulang field saat memuat.
- **Uji penerimaan.** Tampilan pengguna A tidak muncul untuk B. Kolom yang dicabut tidak dipulihkan. Filter usang diberi penjelasan dan bisa diperbaiki tanpa merusak halaman.
- **Ditunda.** Berbagi antaranggota dan tautan publik.

<a name="a06"></a>

## A06 · Approval Workflow

**F3 · L** — Bertumpu pada [D01](04-pembeda.md#d01), [ActivityLog](../docs/permissions-and-activity.md#activity), notifikasi.

- **Versi awal.** Tampilkan antrean persetujuan, detail perubahan, setujui, tolak dan kembalikan beserta alasan. Gunakan aturan transisi dari D01 untuk setiap aksi.
- **Uji penerimaan.** Dua pemeriksa membuka versi sama. Hanya keputusan pertama berlaku dan pemeriksa kedua mendapat status terbaru. Pemohon tidak dapat menyetujui permintaan sendiri bila aturan melarang.
- **Ditunda.** Delegasi liburan, eskalasi dan tanda tangan.

<a name="a07"></a>

## A07 · Kanban Board

**F4 · L** — Bertumpu pada Query resource, Live Sort, aksi model.

- **Versi awal.** Petakan nilai status ke kolom dan record ke kartu. Sediakan pindah melalui drag atau keyboard, simpan urutan secara transaksional dan izinkan adapter D01 untuk transisi.
- **Uji penerimaan.** Pindah yang ditolak mengembalikan kartu ke posisi semula. Dua pengguna memindahkan kartu sama tanpa menduplikasi data. Uji kolom kosong dan paginasi.
- **Ditunda.** Swimlane, batas kapasitas dan kolaborasi waktu nyata.

<a name="a08"></a>

## A08 · Tree View

**F4 · L** — Bertumpu pada Relasi induk-anak, actions dan tabel.

- **Versi awal.** Tampilkan anak saat node dibuka. Dukung pemindahan, pengurutan antar-saudara, batas kedalaman dan pencarian dengan jalur induk yang diizinkan.
- **Uji penerimaan.** Pindah ke keturunan sendiri atau tenant lain gagal tanpa mengubah urutan. Uji induk tersembunyi dan pemindahan bersamaan.
- **Ditunda.** Virtualisasi pohon sangat besar dan multi-induk.

<a name="a09"></a>

## A09 · Dashboard Builder

**F4 · L** — Bertumpu pada Widget terdaftar, [Settings](../docs/workspaces.md#settings) dan preferensi pengguna.

- **Versi awal.** Buat katalog widget yang diizinkan, tata letak grid responsif, pindah dan ubah ukuran, simpan per pengguna serta pulihkan default panel.
- **Uji penerimaan.** Layout desktop dan ponsel dapat dibuka ulang. Widget yang tak lagi diizinkan tidak menjalankan query. Layout rusak kembali ke default.
- **Ditunda.** Template bersama dan kolaborasi penyunting.

<a name="a10"></a>

## A10 · Gantt Chart

**F5 · XL** — Bertumpu pada Tanggal model, widget Calendar dan aksi terotorisasi.

- **Versi awal.** Mulai dengan tampilan rentang waktu, milestone dan ketergantungan selesai-ke-mulai. Tambahkan perubahan tanggal dengan pratinjau konflik dan alternatif formulir untuk keyboard.
- **Uji penerimaan.** Uji pergantian zona waktu, durasi nol, siklus dan konflik jadwal. Perubahan tidak valid tidak tersimpan. Batasi muatan data sesuai rentang terlihat.
- **Ditunda.** Critical path, alokasi kapasitas dan penjadwalan otomatis.

<a name="a11"></a>

## A11 · Pivot Table

**F5 · L** — Bertumpu pada Agregasi query, definisi dataset [D03](04-pembeda.md#d03).

- **Versi awal.** Pilih dimensi baris, kolom dan agregat dari daftar yang diizinkan. Hitung di server. Batasi jumlah sel dan sediakan total per kelompok.
- **Uji penerimaan.** Bandingkan count, sum dan nilai kosong dengan dataset acuan. Filter tenant berlaku sebelum agregasi. Permintaan yang terlalu besar diminta mempersempit filter.
- **Ditunda.** Kalkulasi bebas, drill-through dan ekspor pivot native.

<a name="a12"></a>

## A12 · Report Builder

**F5 · L** — Bertumpu pada [D03](04-pembeda.md#d03), Forms dan Tables.

- **Versi awal.** Buat wizard untuk memilih dataset, kolom, filter, grup dan format. Tampilkan pratinjau terbatas, simpan versi rancangan dan kirim pekerjaan ekspor ke D03.
- **Uji penerimaan.** Pratinjau dan ekspor pada data yang sama memiliki total identik. Cabut hak setelah job dibuat dan pastikan worker tidak menerbitkan hasil yang sudah dilarang.
- **Ditunda.** SQL bebas dan penyunting cetak per piksel.

<a name="a13"></a>

## A13 · Theme Builder

**F5 · M** — Bertumpu pada [Settings](../docs/workspaces.md#settings), [C09](03-core.md#c09), token warna Panel.

- **Versi awal.** Pilih palet, tipografi dan kepadatan dari token terdaftar. Tambahkan pratinjau terang/gelap, validasi kontras, publikasi dan pemulihan versi.
- **Uji penerimaan.** Tema draft hanya terlihat bagi penyunting. Reset mengembalikan tampilan bawaan dan konfigurasi berisi CSS arbitrer ditolak.
- **Ditunda.** CSS khusus dan pasar tema.

<a name="a14"></a>

## A14 · Plugin Manager

**F5 · M** — Bertumpu pada IPlugin dan registrasi Panel, [Settings](../docs/workspaces.md#settings).

- **Versi awal.** Inventarisasi plugin yang terpasang, ID, versi, dependensi dan status. Izinkan perubahan konfigurasi untuk plugin yang mendukungnya. Tandai perubahan registrasi yang butuh restart.
- **Uji penerimaan.** ID ganda dan dependensi hilang ditampilkan jelas. Menonaktifkan fitur juga mencegah akses langsung ke aksi terkait setelah konfigurasi berlaku.
- **Ditunda.** Instalasi NuGet dari browser, pemuatan assembly dinamis dan marketplace.
