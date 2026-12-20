# Hasil Fase 2 · Workspace dan pengalaman pengembang

[Kembali ke rencana](README.md) · [Panduan penggunaan](../docs/workspaces.md)

Sepuluh inisiatif F2 sudah diimplementasikan dan diuji secara lokal. Bersama lima inisiatif F1, totalnya 15 dari 54. Sebanyak 39 inisiatif tersisa di fase berikutnya. Package belum dipublikasikan ke NuGet.

## Hasil per inisiatif

| ID | Hasil yang bisa dicoba | Batas versi ini |
|---|---|---|
| P03 | [Settings](../docs/workspaces.md#settings) dengan nilai bawaan, validasi, revisi, reset dan invalidasi cache setelah commit | Nilai disimpan sebagai JSON. Hindari data rahasia. |
| P04 | [Tenancy](../docs/workspaces.md#tenancy) pada model, request, job, cache dan file | Satu database bersama. Aktifkan perlindungan per model dan batasi SQL mentah secara eksplisit. |
| P05 | [Health](../docs/workspaces.md#health) untuk liveness, readiness dan rincian berizin | Aplikasi menetapkan izin operator dan pemeriksaan tambahan. |
| A04 | [Teams](../docs/workspaces.md#teams) untuk undangan, keanggotaan, pemilihan tim dan alih kepemilikan | SampleApp menerima akun terverifikasi yang sudah terdaftar. Undangan berlaku tujuh hari. |
| A05 | [Saved Filters](../docs/workspaces.md#views) untuk menyimpan, menyalin, mereset dan memilih tampilan bawaan | Privat per pengguna, panel, tenant, resource dan induk. Maksimal 30 tampilan per konteks. |
| C01 | [Binding slug](../samples/SampleApp/app/Workspaces/TeamPanel.cs) dengan policy dan pembuatan URL | Kunci string didaftarkan eksplisit. Hasil yang ambigu menghasilkan 404. |
| C02 | [Redirect, View dan Fallback](../docs/routing.md#route-helpers) mengikuti middleware grup | GET dan HEAD, tujuan redirect lokal. |
| C03 | [Ask, Confirm dan Select](../docs/console.md#prompts) mendukung mode noninteraktif | Konfirmasi otomatis ditolak di CI. |
| C04 | [Tabel dan progres](../docs/console.md#prompts) untuk terminal dan log | Teks biasa untuk keluaran yang dialihkan. |
| C05 | [dotblaze doctor](../docs/console.md#doctor) dengan laporan JSON dan kode keluar | Pemeriksaan database memerlukan `--connect` dan aplikasi tepercaya yang sudah dibangun. |

## Verifikasi lokal

- Build solusi berhasil tanpa peringatan atau error. Framework lulus 931 tes, SampleApp 306 dan CLI 13. Sebanyak 33 tes layanan AI dan satu tes Oracle dilewati.
- [Tes workspace](../tests/SampleApp.Tests/WorkspaceTest.cs) mencakup rollback pengaturan, dua job tenant berbeda pada worker yang sama, kegagalan readiness, penolakan undangan yang salah atau usang, akses dari tab lama, serta pemulihan setelah kolom tampilan dihapus.
- [Tes Chromium](../tests/Browser/panel.editorial.e2e.js) mencakup alur editorial, pembuatan tim, penerimaan undangan, pemilihan workspace dan tampilan privat. [Regresi Panel](../tests/Browser/panel.e2e.js) juga lulus.
- Aplikasi konsumen .NET 10 memakai feed NuGet lokal. Lima package baru diuji satu per satu. Teams, SavedFilters dan Health juga diuji bersama. Keenam konfigurasi berhasil menjalankan migrasi dua kali, diagnosis, rollback dan migrasi ulang.
- Pada SQLite yang sudah dimigrasi, `doctor --connect --json` berhasil. Saat file belum ada, proses keluar dengan kode 1 tanpa membuat file.

## Sebelum rilis

Docker tidak aktif saat pengujian sehingga verifikasi database terbatas pada SQLite. Jalankan matriks driver di CI sebelum menyatakan dukungan lintas database. Cadangkan data sebelum migrasi. Rollback migrasi package menghapus tabel pengaturan, tampilan, tim dan undangan terkait. Pulihkan cadangan bila data perlu dipertahankan.
