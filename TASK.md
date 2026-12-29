# TASK：PC用リファクタリング（推奨順序）

> 対象：ルート直下 `*.cs`（55件・12,729行）のみ。`MangaViewer.Android/`・`MangaViewer.Tests/`・`DbTestApp/`・`.tmp/`・`obj/` は対象外。
> 前提：1タスク＝1 ACT。順序を守り、前のタスクのビルド確認が終わるまで次のタスクに進まない。
> 検証：各タスク後に `dotnet build -c Release -r win-x64 --self-contained true`（publish先：`C:\source\repos\MangaViewer\bin\Release\net8.0-windows\win-x64\publish`）で確認。`MangaViewer.Tests` があれば `dotnet test` も実施。
> 変更禁止：挙動・仕様・ログ出力先（`error.log` はエラー専用）の変更は原則なし。移動のみ。

## 優先順位

- [x] TASK-1：`CJManager.cs` 削除（デッドコード）
- [x] TASK-2：`Form1.cs` 分割
- [ ] TASK-3：`FolderService.cs` 分割
- [ ] TASK-4：`CbzManager.cs` 分割
- [ ] TASK-5：`SettingsDialog.cs` Designer化
- [ ] TASK-6：`CjService.cs` 分割
- [ ] TASK-7：`Cbz*` 橋渡し層の統合・`VolumeNameParser` 重複解消
- [ ] TASK-8：`static` グローバル化の解消（`SettingsManager`・`NavigationHandler`・`FormNavigator`・`KeyboardInputHandler`・`StartupHandler`・`RarProcessor`）
- [ ] TASK-9：掃除（`navInterface.cs`・`TestAccess.cs`・`StartupFolderSelector.cs`・`CbzUiBridge.cs`・`CbzRuntimeState.cs`）

---

## TASK-1：`CJManager.cs` 削除（デッドコード）

- [x] `CJManager.` の参照がゼロであることを再確認（`grep -r "CJManager\." --include="*.cs" .` で0件）
- [x] `CJManager.cs` を削除し、`MangaViewer.csproj` の該当 `Compile` 行がある場合は削除
- [x] ビルド確認（TASK-1 のみ）

## TASK-2：`Form1.cs` 分割（994行・約79メソッド）

- [x] `InitializeComponent`（662行〜）を `Form1.Designer.cs` に移す
- [x] CJ同期・読込（`LoadCjForParent*`・`SyncCjForParentAsync`・`CreateCjForParent*`・`UpdateAndSaveCommonCache`）を `Form1.Cj.cs` へ
- [x] 再生・表示（`DisplayImages`・`UpdateLayout`・`UpdateInfoLabel*`・`ApplyPlaybackStartPosition`・`RememberCurrentPlaybackPosition`）を `Form1.Playback.cs` へ
- [x] CBZ遷移（`SwitchToNextCbxAsync`・`SwitchToPreviousCbxAsync`・`ScheduleNavigationCbzPreload`・`BeginCbzLoadGeneration`・`IsLatestCbzLoadGeneration`）を `Form1.CbzNavigation.cs` へ
- [x] 残り（コンストラクタ・`Form1_Load`・`OnFormClosing`・`OnShown`・`ProcessCmdKey`）は `Form1.cs` に残す
- [x] `partial class` のまま挙動不変であることを確認し、ビルド＋手動動作確認（起動・フォルダ切替・CBZ送り・再生位置復元）

## TASK-3：`FolderService.cs` 分割（973行・約34メソッド・3クラス）

- [ ] `CjFolderEntry`・`CjRoot` を `CjModels.cs` へ
- [ ] 索引構築（`BuildFolderIndex`・`BuildFolderIndexWithCj`・`LoadCachedFolderMeta`・`RescanFolderUsingRules`・`UpdateCommonCache`・`ApplyCommonCacheSeeds`）を `FolderIndexBuilder.cs` へ
- [ ] JSON入出力（`LoadCj`・`SaveCj`・`ReadFolderJson`・`SaveImageCountJson`・`SaveFolderMetaJson`・`SaveRatingToFolder`・`CjExists`・`GetCjFilePath`・`GenerateCjFileName`）を `FolderJsonCache.cs` へ
- [ ] 計算・統計（`CountImages`・`CountImagesWithoutCbzFallback`・`CountCbzFiles`・`ExtractNumberFromFileName`・`ProbeFirstSupportedImagePath`・`ComputeFilterStats`・`ComputeDisplayStats`・`GetCachedOrCount`・`GetFolderDisplayData`・`BuildSubfolderList`・`LoadAndSortImages`・`IsFolderNotNewerThanJson`・`IsReadOnlyFolder`）を `FolderStatsCalculator.cs` へ
- [ ] `FolderService` 本体は公開API（`SetStatusCallback`・`StartTimeout`・`GetFolderNameWithCbzCount`）の薄いファサードにし、既存呼び出しをそのまま通す
- [ ] ビルド＋手動動作確認（フォルダ一覧表示・CJ作成・評価保存）

## TASK-4：`CbzManager.cs` 分割（744行・約46メソッド）

- [ ] 抽出・展開（`RefreshCurrentImagePaths`・`TryRecoverToPlayableCbx`・`TryResolveCacheArea`・`SetCurrentImagePaths`）を `CbzExtractionService.cs` へ
- [ ] キャッシュ除去・取得（`TryAcquireCache`・`TryAcquireCacheCore`・`TrimCacheDirectories`・`IsExtractionPending`・`ClearAllCache`）を `CbzCacheTrimmer.cs` へ
- [ ] 復旧・警告（`ShowRecoveryWarning`・`NotifyCacheStatus`・`Reset`）を `CbzRecoveryService.cs` へ
- [ ] `CbzManager` は公開API（`InitializeForFolder`・`SwitchToNextCbx`・`SwitchToPreviousCbx`・`PreloadNextCbx`・`PreloadFirstCbxForFolder`・`PreloadForNavigationContext`・`StartBackgroundListPreloadAsync`・`CancelBackgroundListPreload`・`GetCurrentImagePaths`・`MoveToNextCbxIfEndReached`・`MoveToPreviousCbxIfAtStart`・`SwitchToCbx`・`ScheduleNeighborPreloads`）のファサードにし、内部委譲のみ
- [ ] ビルド＋手動動作確認（CBZ開く・前後送り・キャッシュ再利用・復旧警告）

## TASK-5：`SettingsDialog.cs` Designer化（733行）

- [ ] `InitializeComponent`（126〜506行）を `SettingsDialog.Designer.cs` に移す
- [ ] 読込・保存（`LoadSettings`・`SaveSettingsToFile`・`BtnOk_Click`・プロパティ群）を `SettingsBinder.cs` に移す
- [ ] フィルタ統計（`UpdateFilterStats`・`GetRootFolder`）を `FilterStatsHelper.cs` へ
- [ ] ビルド＋手動動作確認（設定開く・保存・再読込・フィルタ統計）

## TASK-6：`CjService.cs` 分割（615行・static）

- [ ] 共通キャッシュ（`LoadCommonCache`・`SaveCommonCache`・`CommonCacheEntry`）を `CjCommonCache.cs` へ
- [ ] 作成・同期（`FindAndLoadCj`・`CreateCj`・`CreateForParent`・`SyncForParent`・`ScanFolderEntry`）を `CjSync.cs` へ
- [ ] マージ・共有（`LoadBestCjForParent`・`TryLoadMergedCj`・`TryLoadShared`・`TryRepair`・`CloneCj`・`ComputeHash`・`GetSharedCacheFilePath`・`GetOrCreateWriterId`・`GetFolderLastWriteMs`・`GetFileLastWriteUtcMs`）を `CjMerge.cs` へ
- [ ] 保存・読込（`LoadCjFromFile`・`SaveCjSynced`・`TryWriteAtomic`・`BuildCjJson`）を `CjStore.cs` へ
- [ ] `CjService` は公開APIのファサードとして残し、既存呼び出し（`FolderService`・`Form1`・`RatingService`・`StartupHandler`・`CommonCacheDialog`）を不変に保つ
- [ ] ビルド＋手動動作確認（CJ作成・同期・共有フォルダ・共通キャッシュ）

## TASK-7：`Cbz*` 橋渡し層の統合・重複解消

- [ ] `CbzFormBridge`・`CbzSelectionBridge`・`CbzUiBridge`・`CbzStatusHelper`・`CbzRecoveryHelper`・`CbzDialogLayout` のうち呼び出し元が1件のものは呼び出し元へ直接戻す
- [ ] `CbzVolumeComparer.cs` 内 `CbzVolumeNameParser` と `VolumeNameParser.cs` を1つに統一（正規表現・`ExtractVolumeNumber`・`NormalizeFullWidthDigits`）
- [ ] ビルド＋手動動作確認（CBZ選択・キャッシュ表示・警告）

## TASK-8：`static` グローバル化の解消

- [ ] `SettingsManager`・`NavigationHandler`・`FormNavigator`・`KeyboardInputHandler`・`StartupHandler`・`RarProcessor` をインスタンス化し、`Form1` から注入
- [ ] `MessageBox` 表示を各 `*Handler` から `Form1` 側へ移す（`KeyboardInputHandler`・`StartupHandler`）
- [ ] ビルド＋手動動作確認（キーボード操作・起動時選択・RAR分割）

## TASK-9：掃除

- [ ] `navInterface.cs`（0バイト）・`TestAccess.cs`（2行）を削除
- [ ] `StartupFolderSelector.cs`（17行）・`CbzUiBridge.cs`（24行）・`CbzRuntimeState.cs`（25行）を呼び出し元へ統合
- [ ] 最終ビルド＋`MangaViewer.Tests` 実行
