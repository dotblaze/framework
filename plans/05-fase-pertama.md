# F1 · Implementasi hak akses, audit dan pencarian Panel

[Rencana utama](README.md) · [Package](01-package.md) · [Panel](02-panel.md)

**Status 20 Desember 2026** — P01, P02, A01, A02, dan A03 telah diimplementasikan di workspace. Lihat [panduan penggunaan dan demo](../docs/permissions-and-activity.md) serta [Global Search](../docs/panel-resources-global-search.md). Nomor PR di bawah menjelaskan pembagian pekerjaan yang direncanakan. Belum ada PR atau publikasi NuGet.

## Hasil pelaksanaan

- **Build dan regresi.** Build solution berhasil. Di SDK 11.0.101 dengan target net10.0, 301 tes SampleApp, 929 tes framework dan 11 tes CLI lulus. Sebanyak 33 tes provider AI langsung dan satu tes Oracle dilewati.
- **Package.** Enam kombinasi konsumen NuGet lokal lulus instalasi dan siklus migrate, migrate ulang, rollback, lalu migrate kembali. Kombinasinya adalah tiap package domain sendiri, keduanya bersama, tiap plugin sendiri dan kedua plugin bersama.
- **Pencarian.** [Fixture SQLite](../tests/SampleApp.Tests/GlobalSearchTest.cs) memakai lima resource, masing-masing 1.000 record. Pada satu pengukuran lokal setelah pemanasan, 20 request menghasilkan p50 6,26 ms dan p95 6,99 ms. Pencarian satu kecocokan per resource memakai lima query ke tabel post. Pencarian umum berhenti pada 20 hasil. Angka ini hanya menggambarkan fixture lokal.
- **Alur pengguna.** [Tes HTTP dan Live](../tests/SampleApp.Tests/EditorialTest.cs) memeriksa isolasi dua tim, revisi bersamaan, admin terakhir, pencabutan akses, rollback, retensi dan siklus model. Skenario Chromium Panel dan Editorial lulus, termasuk navigasi keyboard dan tampilan ponsel.
- **Perbedaan desain.** Katalog kode izin berada dalam aplikasi. Tabel `permission_grants` menyimpan kode per role, sedangkan `permission_scopes` memegang satu revisi per lingkup. Cache hanya aktif selama GET di luar transaksi. Riwayat wajib memakai koneksi default dan transaksi eksplisit. Pengelolaan tim lengkap tetap berada di F2.
- **Belum diverifikasi.** Docker lokal tidak aktif. Uji lintas database, upgrade dari instalasi produksi dan pemulihan pada salinan database produksi masih perlu dilakukan sebelum rilis.

## Skenario acuan

Gunakan dua workspace, masing-masing dengan post berjudul sama. Siapkan admin, editor, pemeriksa dan pengguna tanpa akses. Di workspace A, admin memberi role editor, editor mengubah judul post miliknya dan pemeriksa melihat satu entri riwayat. Cabut role editor. Coba simpan lagi lewat tab lama, URL langsung dan aksi Live. Semuanya harus ditolak tanpa perubahan data. Cari judul yang sama di workspace B untuk memastikan judul, tautan, jumlah hasil dan riwayat A tidak muncul.

[Workspace contoh](../samples/SampleApp/app/Providers/Panel/WorkspacePanelProvider.cs) sekarang memakai [user sebagai tenant personal](../samples/SampleApp/app/Models/User.cs). [PostPolicy](../samples/SampleApp/app/Policies/PostPolicy.cs) membatasi akses menurut pemilik. Pertahankan keduanya. Buat fixture multi-anggota terpisah untuk skenario di atas, dengan aturan kepemilikan editor dan hak baca pemeriksa yang eksplisit. Jangan memperluas akses aplikasi contoh lama hanya demi demo. Keanggotaan fixture boleh disediakan lewat seed sampai [A04](02-panel.md#a04) tersedia.

## Urutan PR dan batas tiap perubahan

Nomor ini menunjukkan urutan kerja yang disarankan. Setiap PR menyertakan pengujian atas perubahannya. Usaha merancang fixture dan pemeriksaan rilis sudah masuk ke estimasi F1.

| PR | Cakupan dan hasil | Bergantung pada | Bukti sebelum digabung |
|---|---|---|---|
| 01 | Bekukan perilaku Gate, Policy, tenant personal dan urutan event model. Buat fixture dua workspace dan uji batas transaksi. | Baseline | Aplikasi tanpa package tetap lulus. Catat kapan nilai lama tersedia dan kapan write terjadi. |
| 02 | Tambahkan proyek P01, provider, konfigurasi, migration, model dan indeks. | 01 | Install, migrate, ulang migrate dan rollback pada database uji. Role bernama sama bisa ada di dua workspace. |
| 03 | Tambahkan layanan assignment, pencabutan, sinkronisasi, pembacaan izin, integrasi Gate eksplisit dan satu contoh HTTP. | 02 | Uji konkurensi, pembatasan akses dan pencabutan. Package hasil pack bekerja tanpa P02 dan Panel. |
| 04 | Tambahkan proyek P02, migration, pencatatan manual dalam transaksi, kueri riwayat dan retensi. | 01 | Uji kegagalan penulisan audit, rollback serta redaksi. Package dapat dipasang tanpa P01 dan Panel. |
| 05 | Tambahkan listener untuk model terpilih, perubahan field dan contoh API konsumen. Buat contoh integrasi P01 dengan P02 di aplikasi. | 03, 04 untuk demo terpadu | Satu edit menghasilkan satu riwayat. Pencabutan role tercatat. Gagal audit wajib membatalkan mutasi. |
| 06 | Tambahkan A03 sebagai plugin pembaca riwayat. | 05 | Uji paginasi, urutan deterministik, pembatasan field dan izin yang dicabut ketika panel sedang terbuka. |
| 07 | Tambahkan A02 sebagai plugin pengelolaan role, matriks izin dan assignment. | 03, 05 | Cegah eskalasi izin, assignment lintas tenant, kehilangan admin terakhir dan perubahan dari tab usang. |
| 08 | Tambahkan A01 berupa kontrak pencarian resource, UI topbar dan navigasi keyboard. | 01, dapat dikerjakan terpisah | Uji hasil terotorisasi, fokus, request terlambat dan jumlah query. Fitur berjalan tanpa P01, P02 dan Scout. |
| 09 | Satukan demo, cek hasil pack, upgrade, dokumentasi dan pengujian lintas database. | 06–08 untuk F1 penuh | Bukti instalasi bersih, rekaman hasil tes, daftar batas dukungan dan cara menonaktifkan setiap integrasi. |

**Batas rilis kecil** — Sesudah PR 05, jalankan bagian PR 09 untuk P01 dan P02. Uji pemakaian melalui HTTP dan layanan tanpa menunggu layar Panel. Minta satu aplikasi konsumen menjalankan skenario sebelum menetapkan API stabil.

## Desain P01 · Permission

Gunakan [Gate yang ada](../src/DotBlaze/Auth/Gate.cs) dan identitas dari [IAuthenticatable](../src/DotBlaze/Auth/Auth.cs). Contoh nama layanan baru di bawah masih perlu diuji pada aplikasi konsumen.

| Penyimpanan usulan | Kolom inti | Aturan |
|---|---|---|
| `permissions` | id, code, description | Kode unik, stabil dan didaftarkan aplikasi, misalnya `posts.update`. |
| `roles` | id, scope_type, scope_key, name, version | Unik per lingkup dan nama yang dinormalisasi. Gunakan lingkup aplikasi eksplisit untuk instalasi tanpa tenant. |
| `role_permissions` | role_id, permission_id | Pasangan unik dengan foreign key. |
| `subject_roles` | subject_type, subject_key, role_id | Pasangan subjek dan role unik. Ambil lingkup dari role, periksa keanggotaan saat assignment dan saat membaca hak. |

1. Tetapkan alias tipe pengguna dan format ID stabil. Uji ID numerik, GUID dan string yang bentuknya mirip. Lingkup aplikasi tidak otomatis memberi akses tenant. Jika tenant wajib tetapi hilang, tolak operasi.
2. Usulkan operasi `AssignRole`, `RevokeRole`, `SyncRoles` dan `HasPermission`. Gunakan transaksi untuk perubahan relasi, revisi untuk mendeteksi edit bersamaan dan validasi seluruh daftar sebelum menulis. Pemberian ulang role yang sama tidak membuat relasi ganda.
3. Daftarkan ability tertentu lewat `Gate.Define` asinkron. Dalam Policy record, gabungkan izin, keanggotaan dan kepemilikan. Hindari jalan pintas global melalui `Gate.Before` yang dapat memutuskan hasil sebelum Policy berjalan. Tidak ada perubahan prioritas Gate lama.
4. Mulai dengan pembacaan DB dan memoization dalam satu request. Hapus hasil lokal saat assignment berubah atau transaksi dibatalkan. Ukur jumlah query pada daftar 25 record sebelum mempertimbangkan cache terdistribusi.
5. Untuk admin terakhir, serialkan perubahan terhadap satu revisi per lingkup dan hitung ulang admin aktif dalam transaksi. Uji dua admin yang mencoba mencabut satu sama lain secara bersamaan. Sediakan prosedur bootstrap admin lewat seed yang dijalankan operator.

## Desain P02 · ActivityLog

Gunakan satu tabel usulan `activity_entries` dengan ID, waktu UTC, lingkup, tipe dan ID pelaku, tipe dan ID subjek, aksi, ID korelasi dan JSON nilai sebelum/sesudah. Simpan identitas pelaku sistem secara eksplisit untuk job. Indeks utama riwayat memakai lingkup, subjek, waktu dan ID. Indeks tambahan untuk retensi memakai waktu dan ID.

- **Batas transaksi.** Untuk audit wajib, bungkus mutasi dan insert audit dengan [transaksi DB](../src/DotBlaze/Database/DB.cs) pada koneksi yang sama. Jika listener berjalan setelah write tanpa transaksi luar, tandai mode itu sebagai pencatatan tanpa jaminan atomik. Mode wajib harus menolak sebelum write bila prasyarat belum terpenuhi. Uji dulu pada PR 01 apakah diperlukan perubahan kecil di core.
- **Nilai lama dan baru.** Periksa [siklus model](../src/DotBlaze/Database/Model.cs). Ambil snapshot saat Updating dan selesaikan saat Updated untuk properti yang benar-benar ditulis. Tangani Created, Deleted, soft delete serta restore secara terpisah. Hindari mencatat dua kali saat beberapa event mewakili satu aksi. Hapus snapshot yang tersisa akibat kegagalan.
- **Privasi.** Daftarkan kolom yang boleh dicatat per model. Mulai dari judul post. Abaikan password, secret, token, isi berkas dan payload request mentah. Batasi panjang nilai sebelum serialisasi. Cek data tersimpan dan respons yang dikirim ke browser. Hindari listener pada tabel audit itu sendiri.
- **Cakupan.** Dokumentasikan perilaku `SaveQuietly`, penulisan massal serta SQL mentah yang dapat melewati event model. Untuk kebutuhan tersebut sediakan pencatatan manual dalam transaksi. Pengiriman notifikasi opsional dilakukan setelah commit.
- **Retensi.** Batasi perintah pembersihan dengan tanggal batas, ukuran batch, lingkup dan pratinjau jumlah row. Pastikan proses dapat dilanjutkan dan menyisakan entri yang masih berlaku. Jangan mengaktifkan penghapusan terjadwal secara default.

## Desain integrasi Panel

| Fitur | Titik integrasi | Perilaku yang diuji |
|---|---|---|
| [A01](02-panel.md#a01) | [Topbar](../src/DotBlaze.Panel/Views/Panel/Shell/Topbar.blade.html), hook dan query resource | Opt-in per resource. Awali dengan minimal dua karakter, jeda 250 ms, maksimal lima hasil per resource dan 20 total. Ukur dulu dengan lima resource berisi masing-masing 1.000 record. Hindari memuat seluruh tabel. |
| [A02](02-panel.md#a02) | [Plugin](../docs/panel-advanced-modular-architecture-ddd.md), Forms, Tables, Actions | Pisahkan izin melihat daftar, mengelola role, mengubah hak dan memberikan role. Ambil ulang versi, hak operator, tenant dan target pada konfirmasi. Tampilkan perbedaan sebelum simpan. |
| [A03](02-panel.md#a03) | Halaman detail [PostResource](../samples/SampleApp/app/Panel/Resources/Posts/PostResource.cs) dan Infolists | Wajib lulus izin melihat record dan membaca audit. Gunakan waktu dan ID sebagai urutan. Mulai dari 20 entri per halaman. Untuk record yang telah dihapus, tutup akses melalui halaman detail biasa. |

Angka di atas adalah parameter awal untuk pengujian. Untuk A01 ukur p50, p95 dan jumlah query pada fixture yang sama. Tolak implementasi yang menjalankan satu query tambahan untuk setiap kandidat hasil. Jika Policy memerlukan relasi, siapkan pemuatan berkelompok. Terapkan otorisasi sebelum membentuk judul, cuplikan atau hitungan. Batasi jumlah kandidat yang diperiksa dan kembalikan lebih sedikit hasil bila perlu.

## Matriks verifikasi dan pemulihan

| Area | Kasus wajib | Bukti |
|---|---|---|
| Otorisasi | Guest, izin tidak dikenal, editor pemilik, editor lain, tenant berbeda, role dicabut, admin terakhir | Periksa hasil layanan, status HTTP, penolakan aksi Live dan isi database sesudahnya. |
| Audit | Create, dua update, simpan tanpa perubahan, hapus, restore, rollback, kegagalan audit dan job | Periksa jumlah entri, urutan, identitas, nilai lama/baru dan ketiadaan data sensitif. |
| Kompatibilitas | Tanpa package, hanya P01, hanya P02, keduanya tanpa Panel, Panel dengan setiap plugin | Install paket hasil pack dalam proyek baru tanpa referensi proyek sumber. Jalankan contoh sesuai kombinasi. |
| Data | SQLite, PostgreSQL, MySQL dan SQL Server sesuai matriks CI | Uji migration, indeks unik, rollback dan dua penulis bersamaan. Catat driver lain sebagai belum diuji hingga ada bukti. |
| Antarmuka | Keyboard, ponsel, tema gelap, hasil kosong, tab lama, request tidak berurutan | Tes Playwright di SampleApp dan pengujian server terpisah untuk permintaan yang melewati UI. |

Rujuk [tes otorisasi](../tests/DotBlaze.Tests/AuthorizationTest.cs), [tes package](../tests/DotBlaze.Tests/PackageTest.cs), [tes Panel Live](../tests/SampleApp.Tests/PanelLiveTest.cs), [smoke test package](../tests/package-smoke.py) serta [CI](../.github/workflows/ci.yml). Perintah berikut ditujukan untuk tahap implementasi dari root repositori.

```powershell
dotnet build DotBlaze.slnx
dotnet test tests/DotBlaze.Tests
dotnet test tests/SampleApp.Tests
dotnet test tests/DotBlaze.Cli.Tests
```

**Peluncuran.** Terapkan migration aditif terlebih dahulu. Pasang role awal dan bandingkan hasil pemeriksaan dengan Policy lama pada data uji. Aktifkan integrasi per aplikasi, mulai dari operator terbatas. Pantau penolakan yang tidak diharapkan, kegagalan audit dan jumlah query.

**Jika perlu mundur.** Nonaktifkan plugin dan fitur pencarian secara terpisah. Kembalikan pemeriksaan akses ke versi yang sudah diverifikasi. Jika akses aman tidak bisa dipastikan, hentikan sementara aksi terkait. Pertahankan tabel dan data audit sampai pemulihan selesai. Uji langkah ini di database salinan sebelum penerapan.
