# Core framework dan tooling

[Kembali ke rencana utama](README.md) · [Arti fase dan ukuran](README.md#estimasi) · [Rincian fase pertama](05-fase-pertama.md)

**Status usulan.** Semua nama, API, batas versi awal dan skenario uji di bawah merupakan target pengembangan.

Bagi perubahan menurut pemiliknya. Routing, serialisasi, middleware dan console aplikasi masuk ke core bila bebas dependensi berat. Generator dan diagnostik melibatkan CLI. Integrasi editor, SPA, PWA dan katalog komponen tetap opsional.

Mulai dengan tes perilaku lama pada [routing](../docs/routing.md), [console](../docs/console.md), [UI](../docs/ui.md) dan [Vite](../docs/vite.md). Buat satu contoh sukses dan satu kegagalan yang bisa direproduksi untuk setiap API. Nama helper dan sintaks di halaman ini masih usulan.

Bandingkan proyek yang dihasilkan sebelum dan sesudah perubahan. Pastikan template default, package yang sudah terpasang dan aplikasi yang dipublikasikan tetap dapat berjalan tanpa memasang tool tambahan.

| ID | Inisiatif | Fase | Ukuran |
|---|---|---|---|
| [C01](#c01) | Route model binding lewat slug | F2 | M |
| [C02](#c02) | Route.Redirect, Route.View dan fallback | F2 | M |
| [C03](#c03) | Prompt interaktif | F2 | S |
| [C04](#c04) | Tabel dan progress bar CLI | F2 | S |
| [C05](#c05) | dotblaze doctor | F2 | M |
| [C06](#c06) | API resource dan collection | F3 | M |
| [C07](#c07) | API versioning | F3 | M |
| [C08](#c08) | Idempotency middleware | F3 | L |
| [C09](#c09) | dotblaze ui layout dan ui theme | F4 | M |
| [C10](#c10) | Ekstensi editor Blade dan Live | F5 | XL |
| [C11](#c11) | Adapter halaman bergaya Inertia | F6 | XL |
| [C12](#c12) | Starter kit SPA Vue dan React | F6 | L |
| [C13](#c13) | PWA dan mode offline | F6 | L |
| [C14](#c14) | Playground komponen Blade | F5 | L |

<a name="c01"></a>

## C01 · Route model binding lewat slug

**F2 · M** — Bertumpu pada Route.cs, Url.cs dan binder di FormRequest.cs.

- **Versi awal.** Sediakan pilihan kolom unik yang didaftarkan aplikasi. Uji sintaks usulan {post:slug} terhadap constraint routing ASP.NET Core sebelum menetapkan API. Sinkronkan pencarian, pembuatan URL dan pemeriksaan Policy.
- **Uji penerimaan.** Slug valid menghasilkan model dan URL yang saling cocok. Slug hilang, milik tenant lain atau terhapus memberi 404. Binding ID dan constraint lama tetap berjalan.
- **Ditunda.** Kunci komposit dan inferensi relasi bertingkat.

<a name="c02"></a>

## C02 · Route.Redirect, Route.View dan fallback

**F2 · M** — Bertumpu pada Router, middleware, Blade.

- **Versi awal.** Tambahkan helper redirect internal, view dengan data statis dan fallback per grup. Tetapkan prioritas setelah route konkret dan pertahankan middleware grup.
- **Uji penerimaan.** Uji GET, HEAD, status redirect, path tidak dikenal, 405 dan fallback API JSON. Route konkret selalu menang terlepas urutan registrasi.
- **Ditunda.** Redirect lintas domain dan aturan rewrite kompleks.

<a name="c03"></a>

## C03 · Prompt interaktif

**F2 · S** — Bertumpu pada Command dan dispatcher console.

- **Versi awal.** Sediakan Ask, Confirm dan Select melalui abstraksi input/output yang dapat diuji. Tentukan default, pembatalan, validasi dan mode noninteraktif.
- **Uji penerimaan.** Uji input kosong, pilihan salah, pembatalan serta stdin dialihkan. CI tanpa input tidak menggantung dan tindakan sensitif tidak disetujui otomatis.
- **Ditunda.** Autocomplete dan pemilih bertingkat.

<a name="c04"></a>

## C04 · Tabel dan progress bar CLI

**F2 · S** — Bertumpu pada Abstraksi console [C03](03-core.md#c03).

- **Versi awal.** Tambahkan tabel dengan header, pemotongan sel dan indikator kemajuan untuk total diketahui atau tidak diketahui. Gunakan keluaran teks biasa ketika dialihkan.
- **Uji penerimaan.** Snapshot terminal sempit dan lebar, teks Unicode, proses gagal dan keluaran tanpa ANSI. Pesan akhir tetap terbaca saat log dialihkan.
- **Ditunda.** Dashboard terminal multi-proses.

<a name="c05"></a>

## C05 · dotblaze doctor

**F2 · M** — Bertumpu pada CLI, template dan pemeriksaan proyek.

- **Versi awal.** Periksa SDK, versi package, konfigurasi wajib, izin direktori, build aset dan status migrasi. Keluarkan saran perbaikan, JSON stabil dan exit code terdokumentasi. Pemeriksaan koneksi dilakukan atas permintaan.
- **Uji penerimaan.** Aplikasi baru, direktori tanpa proyek dan konfigurasi rusak memberi diagnosis berbeda. Output tidak memuat kredensial dan perintah tidak mengubah proyek.
- **Ditunda.** Perbaikan otomatis dan diagnostik remote.

<a name="c06"></a>

## C06 · API resource dan collection

**F3 · M** — Bertumpu pada Respons JSON, paginasi dan relasi model.

- **Versi awal.** Definisikan transformer eksplisit untuk satu objek, koleksi dan paginator. Sertakan relasi hanya saat sudah dimuat. Pisahkan metadata, links dan data.
- **Uji penerimaan.** Uji respons kosong, halaman terakhir dan field bersyarat. Serialisasi koleksi tidak menambah query dan properti tersembunyi tidak tampil secara implisit.
- **Ditunda.** Sparse fieldsets, include dinamis dan standar JSON:API penuh.

<a name="c07"></a>

## C07 · API versioning

**F3 · M** — Bertumpu pada Grup route, URL dan route:list.

- **Versi awal.** Mulai dengan versi di URL dan nama route terpisah. Sediakan metadata versi, tanggal penghentian opsional dan tautan ke pengganti. Pertahankan route lama tanpa versi.
- **Uji penerimaan.** v1 dan v2 untuk resource yang sama punya URL dan kontrak berbeda. Versi asing menghasilkan 404. Uji middleware dan tautan paginator per versi.
- **Ditunda.** Negosiasi versi lewat header dan media type.

<a name="c08"></a>

## C08 · Idempotency middleware

**F3 · L** — Bertumpu pada Middleware, transaksi dan penyimpanan atomik.

- **Versi awal.** Aktifkan per endpoint mutasi. Pisahkan kunci per tenant, pengguna dan route. Simpan identitas muatan, status proses, masa berlaku dan respons yang boleh diulang. Tentukan pemulihan bila worker berhenti.
- **Uji penerimaan.** Dua request serentak hanya menulis satu perubahan DB dalam transaksi yang sama. Muatan berbeda untuk kunci sama menghasilkan konflik. Uji kedaluwarsa, rollback dan pencabutan akses sebelum replay.
- **Ditunda.** Respons streaming dan jaminan eksekusi tunggal untuk layanan eksternal.

<a name="c09"></a>

## C09 · dotblaze ui layout dan ui theme

**F4 · M** — Bertumpu pada Perintah ui component dan katalog UI.

- **Versi awal.** Tambahkan list, add dan pratinjau perubahan untuk layout serta tema. Simpan manifest aset, deteksi konflik dan minta opsi eksplisit untuk menimpa file.
- **Uji penerimaan.** Jalankan pada template bersih dan proyek dengan file yang sudah diedit. Pengulangan tidak menggandakan impor. Aset hasil pemasangan berhasil dibangun.
- **Ditunda.** Katalog jarak jauh dan migrasi tema otomatis.

<a name="c10"></a>

## C10 · Ekstensi editor Blade dan Live

**F5 · XL** — Bertumpu pada Kontrak editor package, parser Blade dan fixture template.

- **Versi awal.** Mulai dengan VS Code. Buat indeks lokal komponen dan directive, completion atribut, navigasi definisi dan diagnosis tag tidak berpasangan. Ukur hasil pada SampleApp dan satu package eksternal.
- **Uji penerimaan.** Uji perubahan nama, proyek majemuk, komponen dari package dan dokumen belum lengkap. Membuka workspace tidak mengeksekusi kode aplikasi.
- **Ditunda.** Visual Studio dan analisis C# penuh. Validasi kebutuhan server bahasa bersama dahulu.

<a name="c11"></a>

## C11 · Adapter halaman bergaya Inertia

**F6 · XL** — Bertumpu pada Response, session, CSRF, validasi dan Vite.

- **Versi awal.** Prototipe kontrak kunjungan awal HTML dan navigasi berikutnya melalui JSON. Uji shared props, redirect, flash, validasi dan pergantian versi aset dengan satu klien Vue. Putuskan kompatibilitas protokol setelah uji.
- **Uji penerimaan.** CRUD yang sama berhasil dengan kunjungan langsung, navigasi, tombol kembali, sesi kedaluwarsa dan kesalahan form. Aplikasi Blade lama tidak berubah.
- **Ditunda.** SSR, partial reload tingkat lanjut dan janji kompatibilitas penuh sebelum uji.

<a name="c12"></a>

## C12 · Starter kit SPA Vue dan React

**F6 · L** — Bertumpu pada [C11](03-core.md#c11), template aplikasi dan auth.

- **Versi awal.** Buat varian Vue terlebih dahulu lalu React dengan kontrak server yang sama. Sertakan login, logout, verifikasi, profil, CRUD, build produksi dan petunjuk migrasi.
- **Uji penerimaan.** Generate kedua varian di direktori kosong, install dependensi terkunci dan jalankan skenario browser yang sama. Template default tetap bebas dependensi SPA.
- **Ditunda.** SSR, aplikasi mobile dan pilihan state manager tambahan.

<a name="c13"></a>

## C13 · PWA dan mode offline

**F6 · L** — Bertumpu pada Vite, asset versioning dan indikator Live offline.

- **Versi awal.** Sediakan manifest, ikon, service worker opt-in dan fallback offline untuk halaman publik yang dipilih. Batasi cache ke aset berversi dan konten publik. Tampilkan instruksi saat mutasi memerlukan koneksi.
- **Uji penerimaan.** Uji pemasangan, kehilangan koneksi, logout, pergantian akun dan pembaruan versi. Halaman privat, payload Live dan respons API pengguna tidak tersedia dari cache offline.
- **Ditunda.** Antrean tulis offline, sinkronisasi konflik dan push notification.

<a name="c14"></a>

## C14 · Playground komponen Blade

**F5 · L** — Bertumpu pada Katalog UI, komponen standalone dan contoh Blade.

- **Versi awal.** Buat katalog lokal untuk pengembangan dengan variasi props, state kosong, error, loading, tema dan ukuran layar. Gunakan contoh yang dikompilasi bersama proyek.
- **Uji penerimaan.** Contoh Form, Table dan Widget dapat dibuka dengan keyboard dan lulus uji browser. Route playground tidak terdaftar di produksi secara default.
- **Ditunda.** Publikasi katalog daring dan editor kode bebas.
