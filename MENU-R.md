# MENU-R

## 機能概要

- **R キーを押下** → 先読み RAR ファイルを検査。
- RAR 内に **複数フォルダー** が存在する場合、ダイアログで確認。
- ユーザーが **OK** を選択したら、**解凍 → ZIP 圧縮 → NAS 保存** を実行。
- UI は常に応答し続け、進捗は `labelInfo` へ表示。

## 実装計画（2フェーズ）

### フェーズ 1 – 先読み RAR 検査 & ダイアログ
1. R キー入力ハンドラを実装。
2. `AppPaths.CacheDir` から RAR を検索。
3. RAR が無い場合は NAS からコピー（非同期）。
4. `SharpCompress` でフォルダー数を判定（≥2 なら対象）。
5. 判定結果をダイアログに表示し、ユーザー確認を取得。

### フェーズ 2 – 解凍・ZIP・NAS 保存
1. 一時ディレクトリへ RAR を解凍（`Task.Run`）。
2. 各サブフォルダーを `System.IO.Compression.ZipFile.CreateFromDirectory` で ZIP。
3. ZIP ファイルを NAS へ移動/コピー。
4. 一時ディレクトリを削除。
5. 成功/失敗を UI とログへ通知。

## 注意点
- UI スレッドをブロックしないよう、すべての I/O は非同期で実行。
- `CancellationTokenSource` で途中キャンセルをサポート。
- 進捗は `IProgress<string>` を利用し、`labelInfo` に表示。
- エラーは `MessageBox` でユーザーに報告し、`StartupHandler.WriteErrorLog` に記録。\n\n## �����ڍ�\n\n### �t�F�[�Y?1 ? R�L�[���̓n���h�����O\n- KeyboardInputHandler.HandleKeyDown �� R �L�[�����ǉ����ARarProcessor.ProcessRarForCurrentFolder ���Ăяo���B\n\n### �t�F�[�Y?2 ? RAR �������W�b�N\n- RarProcessor.cs ��V�݂��A�ȉ�������:\n  - RAR �̑��݊m�F�� NAS ����̃R�s�[\n  - �t�H���_�[������\n  - �𓀁EZIP ���k�ENAS �ۑ�\n  - �i���X�V (IProgress<string>) �� UI �ւ̕\��\n  - �G���[�n���h�����O�ƃ��O�L�^
