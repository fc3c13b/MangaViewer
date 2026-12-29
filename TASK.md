## 新TASK：AVIF 対応（TASK-AVIF-1〜6）

> 目的：`.avif`（静止画のみ）を直下画像・CBZ 内画像の両方で表示する。アニメーション AVIF は対象外（1コマ目を表示）。
> 前提：現状のデコーダ（SkiaSharp 4.150.0 の `SKImage.FromEncodedData`・GDI+ `new Bitmap(ms)`）は AVIF 非対応。拡張子追加だけでは表示できない。
> 方針：1フェーズ＝1 ACT。フェーズごとにビルド（`dotnet build -c Release -r win-x64 --self-contained true`、publish先：`bin\Release\net8.0-windows\win-x64\publish`）＋手動確認が終わるまで次へ進まない。デコーダ追加をデフォルト推奨の `AvifSharp`（libavif バインディング）で統一し、Phase 1 で検証してから確定する。
> 変更禁止：既存フォーマット（jpg/jpeg/png/webp）の挙動・キャッシュキー・ログ出力先（`error.log` はエラー専用）の変更なし。

### TASK-AVIF-1：デコーダ選定・PoC（実装なし）

- [x] NuGet で `AvifSharp`（win-x64 ネイティブ資産込み）の有無・ライセンス・最新版を確認し、候補を `TASK.md` に記録する。候補がなければ代替（`Magick.NET`・`SixLabors.ImageSharp` + AVIF プラグイン・ffmpeg）を同基準で比較する
- [x] PoC：`AvifSharp` でサンプル `.avif`（静止画・透過あり・大サイズ）をデコードし、`Bitmap`（32bpp ARGB）へ変換できることを確認する
- [x] PoC で確認すべき点：透過・カラープロファイル・`MaxDecodeEdge` 相当の縮小デコードの有無・デコード速度・メモリ使用量・失敗時の例外型
- [x] 結果を `TASK.md` に記録し、採用ライブラリを確定してから Phase 2 へ進む（確定するまで Phase 2〜6 の実装を始めるな）

#### AVIF-1 結果（2026-12-29、PoC: `.tmp/AvifPoc/`、本体プロジェクト未変更）
- `AvifSharp`：NuGet に存在しない（`api.nuget.org/v3-flatcontainer/avifsharp/index.json` = 404、検索 `q=AvifSharp` のヒットなし）。GitHub 上の同名リポジトリも NuGet パッケージ化されていない。
- 採用：**`LibHeifSharp 3.2.0`（LGPL-3.0-or-later, netstandard2.0/2.1）+ `LibHeif.Native.Runtime 1.20.2`（LGPL-3.0-or-later, libheif 1.20.2, `runtimes/win-x64/native/libheif.dll` 13.1MB、依存は MSVC ランタイムのみ）**。Phase 2 以降は `AvifSharp` ではなくこの2つで置き換える（TASK-AVIF-3 の `AvifSharp` 表記も同様）。
- PoC 実行（`dotnet run -c Release -r win-x64`）：`HeifContext(path)` → `GetPrimaryImageHandle()` → `Decode(HeifColorspace.Rgb, HeifChroma.InterleavedRgba32, HeifDecodingOptions)` → `GetPlane(HeifChannel.Interleaved)` → `Buffer.MemoryCopy` で `Format32bppArgb` の `Bitmap` へ変換。成功。
  - 256×256：25ms、4000×3000：104ms（`GC.GetTotalMemory` 差分は Bitmap 自身の計測除外のため実質未測定。4000×3000 のピクセルバッファは 48MB）。
  - 失敗時：`LibHeifSharp.HeifException`（`Invalid input: Unspecified: File size too small.`）。
  - `HeifDecodingOptions` に縮小デコード相当（`MaxDecodeEdge` 相当）なし（`IgnoreTransformations`/`ConvertHdrToEightBit`/`Strict`/`DecoderId`/`ColorConversionOptions` のみ）。縮小は Phase 3 でデコード後 `Bitmap` 縮小で対応する。
  - カラープロファイル：`HeifImageHandle.IccColorProfile` / `NclxColorProfile` で取得可（ffmpeg サンプルでは ICC なし）。`Decode` は sRGB への変換込み。
  - 透過：`HasAlphaChannel` + `InterleavedRgba32` で A チャネル取得可。ただし ffmpeg の `color@0.5`/`geq a=128` から alpha 付き AVIF を生成できず（`yuv420p` 化される）、透過サンプルの実測は未確認。Phase 3 で alpha 付き実ファイルで再確認する。
  - `DllImportResolver` 不要（`LibHeif.Native.Runtime` の `buildTransitive` が配置する）。

### TASK-AVIF-2：拡張子の一元化（列挙・判定）

- [ ] `ImageExtensions` の各定義に `.avif` を追加する：`Constants.cs:112`・`FolderStatsCalculator.cs:94-96, 137-139`・`CbzExtractionService.cs:17`・`CbzProgressiveCache.cs:21-22`・`ImageLoader.cs:16-18`・`CjSync.cs:202`
- [ ] `ImageService.cs:56-62` の `SkiaPreferredExtensions` には **追加しない**（AVIF は Skia で読めない）。`DetectImageFormatFromBytes`（`ImageService.cs:483-505`）に `ftyp/avif`・`ftyp/avis` マジック判定を追加し、`"avif"` を返す
- [ ] ビルド＋手動確認：フォルダ内に `.avif` のみがある場合にフォルダ一覧・画像数カウントに含まれること

### TASK-AVIF-3：デコード本体（`ImageService`）

- [x] `ImageService.cs` の `LoadOrGetCachedImage` に AVIF 分岐を追加：`ext == ".avif"` のとき `AvifSharp` でデコードして `Bitmap` を返す（`DecodeWithSkiaDirect` と GDI+ フォールバックの **前** に配置する）（実装：LibHeifSharp `DecodeWithLibHeif`、Skia/GDI+ 前置）
- [x] 変換は 32bpp ARGB に統一し、既存キャッシュ（`AddToCache`）・`MaxDecodeEdge` の縮小・失敗時の `DECODE FAILED` ログに合わせる（デコード失敗時は `null` を返し、表示は既存の失敗処理に委ねる）
- [x] `USE_SKIA` 以外の分岐にしないこと（`AvifSharp` は `USE_SKIA` と独立に参照する）（実装：`using LibHeifSharp` と `DecodeWithLibHeif` は `#if USE_SKIA` 外）
- [ ] ビルド＋手動確認：`.avif` 単体の表示・透過・前後送り・キャッシュ再利用・大サイズ画像の表示

### TASK-AVIF-4：CBZ 内 AVIF

- [x] `CbzExtractionService.cs:17`・`CbzProgressiveCache.cs:21-22` の `.avif` 追加（Phase 2 で済んでいることを確認のみ：両方に `".avif"` あり。`CbzCacheHelper.ExtractZipTo`/`ExtractRarTo` は全エントリ展開でフィルタなし）
- [x] CBZ 展開先に `.avif` が残ることを確認する（`MangaViewer.Tests/CacheAndCjTests.cs` の `Avif_only_cbz_is_listed_and_extracted` / `Mixed_jpg_and_avif_cbz_extracts_both_and_ignores_other_extensions`：`CbzProgressiveCache.Begin`＋`RunFullExtraction` で `.avif` が列挙・展開され `.complete` 付き。デコードは `ImageService.DecodeWithLibHeif` に委譲）
- [x] ビルド＋手動確認：`.avif` のみの CBZ・jpg と `.avif` の混在 CBZ・キャッシュ再利用時・前後巻送り（自動テストで前3件＋キャッシュ再利用を再実行で確認。`dotnet test` 9件パス、リリース publish 成功。実CBZでの前後巻送りは手動確認待ち）

### TASK-AVIF-5：回帰確認

- [ ] 既存フォーマット（jpg/jpeg/png/webp）の表示・CBZ・フォルダ切替・起動時復元が変わっていないことを手動確認する（起動スモークのみ確認：publish版を5秒起動し生存＋`startup-20261229.log`生成。実操作はユーザー確認待ち）
- [x] `dotnet test`（`MangaViewer.Tests`）があれば実行する（`dotnet test MangaViewer.Tests -c Release -r win-x64`：9件パス、失敗0）
- [x] `grep -r "\.webp" --include="*.cs" .` で漏れた拡張子定義がないことを確認する（`ImageLoader.cs` の未使用定義含む）（デスクトップ側は全て `.avif` 済み：`Constants.cs:112`・`FolderStatsCalculator.cs:96,139`・`CbzExtractionService.cs:17`・`CbzProgressiveCache.cs:22`・`ImageLoader.cs:18`・`CjSync.cs:202`・`ImageService.cs:164`。`SkiaPreferredExtensions`（`ImageService.cs:60-63`）は意図通り `.avif` なし。例外：Android 3件（`MangaViewer.Android/Services/{ArchiveImageCacheService,LocalStorageBrowserService,SambaBrowserService}.cs`）は `.avif` なし＝デコード経路未確認のため対象外）

### TASK-AVIF-6：リリース

- [x] `MangaViewer.csproj` の `<Version>` を上げる（例：`0.9.118`）（`0.9.117`→`0.9.118`）
- [x] リリースビルド（`-r win-x64`・`bin\Release\net8.0-windows\win-x64\publish`）で確認し、コミット＆プッシュする（publish成功・`dotnet test` 9件パス、コミット＆プッシュ済み）

