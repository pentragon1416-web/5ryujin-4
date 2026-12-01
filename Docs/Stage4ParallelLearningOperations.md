# 五竜陣AI強化計画 第4段階：2台並行学習の運用手順

## 1. 基本方針

- PC-AはNormalの自己対戦学習だけを行います。
- PC-BはHardの人間対戦学習だけを行います。
- 両方のPCで、別々のローカルディスク上に5ryujin-4を配置します。
- OneDrive、Dropbox、Google Drive、iCloud Driveなどの自動同期フォルダーには置きません。
- 同じネットワーク共有フォルダーを2台から同時に開かないでください。
- 学習中のプロジェクトをコピー、同期、バックアップしません。バックアップはUnityとPythonを終了してから行います。

推奨配置例：

- PC-A：`C:\GoryujinLearning\Normal\5ryujin-4`
- PC-B：`C:\GoryujinLearning\Hard\5ryujin-4`

## 2. 共通の事前確認

1. Unity HubでUnity 2022.3.62f3をインストールします。
2. Python 3.10以降をインストールします。外部パッケージは不要です。
3. 5ryujin-4を上記のローカルフォルダーへ配置します。
4. Unity Hubから各PCの5ryujin-4を開きます。
5. UnityのConsoleにコンパイルエラーがないことを確認します。
6. `Window > General > Test Runner`のEditModeで全テストを実行します。
7. 全テスト合格を確認してから学習を開始します。

クラウド同期フォルダー上で学習を開始しようとすると、学習画面側で処理を中止します。

## 3. PC-A：Normal自己対戦学習

### 3.1 開始前の状態

- 完了済み反復：45回
- 次の反復：46回
- 次シード：29910
- 採用モデル：`policy-value-20261108_141751_482`
- 学習チェックポイント：`policy-value-20261109_162322_103`
- 進捗：`TrainingArtifacts/iteration_state.json`
- 採用モデル：`TrainingArtifacts/champion.json`
- 学習チェックポイント：`TrainingArtifacts/symmetric_training_checkpoint.json`

### 3.2 学習の開始方法

1. Unityメニューから`Tools > 五竜陣 > 反復学習を実行...`を開きます。
2. Pythonコマンドがインストール済みPythonを指していることを確認します。
3. 採用モデルを`TrainingArtifacts/champion.json`のままにします。
4. 学習途中モデルを`TrainingArtifacts/symmetric_training_checkpoint.json`のままにします。
5. 通常は既定値のまま`1回分を実行`を押します。
6. `旧途中モデルから1回分を実行`は、旧形式モデルから移行するとき以外は押しません。

第46回はシード29910で始まります。開始しただけでは完了回数と次シードは変わりません。自己対戦、Python学習、候補評価、レポート保存がすべて正常終了した後だけ、完了回数46回と次シードへ更新されます。

### 3.3 学習状況の確認方法

- Unityの進捗表示で、自己対戦・Python学習・評価の現在段階を確認します。
- Python学習中はepochの進捗が表示されます。
- Unity Consoleでエラーの有無を確認します。
- `TrainingArtifacts/iteration_日時/`に次のファイルが順次作られます。
  - `selfplay.jsonl`
  - `training.jsonl`
  - `candidate.json`
  - `evaluation_games.jsonl`
  - `report.json`

### 3.4 中断方法

最も安全な方法は、実行中の1回分が終了してからUnityを閉じることです。

緊急停止が必要な場合：

1. Unityを閉じます。
2. Unityが応答しない場合はタスクマネージャーで、そのプロジェクトを開いているUnityを終了します。
3. Python学習中だった場合は、コマンドライン欄で5ryujin-4の`Training\train.py`を実行している`python.exe`だけを終了します。
4. `iteration_state.json`が45回・29910のままであることを確認します。

途中停止した実行フォルダーは調査記録として残します。削除や上書きはしません。

### 3.5 再開方法

1. Unityを再起動します。
2. 全コンパイルが終わるまで待ちます。
3. `Tools > 五竜陣 > 反復学習を実行...`を開きます。
4. `1回分を実行`を押します。

途中停止時は完了回数とシードが確定されないため、第46回・シード29910から再実行されます。学習は直前の正常な`TrainingArtifacts/symmetric_training_checkpoint.json`から再開します。途中epochそのものからではなく、その反復の先頭から安全にやり直します。

### 3.6 結果の確認方法

- `report.json`の`accepted`で採用結果を確認します。
- 正常終了後、`iteration_state.json`が完了46回になったことを確認します。
- 採用されなかった場合も、基準を満たした候補は次回用チェックポイントとして保存される場合があります。
- 採用された場合だけ`champion.json`が更新されます。

## 4. PC-B：Hard人間対戦学習

### 4.1 開始前の状態

- 学習棋譜：88件（Hard対戦71件、Normal対戦17件）
- 現在の採用モデル：`human-policy-20261104-150802`
- 棋譜：`TrainingArtifacts/Hard/Human/`
- 現在モデル：`TrainingArtifacts/Hard/Current/`
- 採用履歴：`TrainingArtifacts/Hard/Adopted/`
- 候補・評価結果：`TrainingArtifacts/Hard/Runs/`

### 4.2 学習の開始方法

1. Unityメニューから`Tools > 五竜陣 > プレイヤー対CPUデータを学習...`を開きます。
2. 学習対象を`AllHumanVsCpu`にします。これが88件すべてを使う設定です。
3. Hard71件だけを比較したい場合は`HardOnly`を選びます。
4. 保存先が`TrainingArtifacts/Hard/Current/human_policy_model.json`であることを確認します。
5. `候補を学習して40局評価`を押します。

候補は`Runs`内へ保存され、先手20局・後手20局の合計40局で評価されます。勝率55%以上の場合だけ採用処理へ進みます。

### 4.3 学習状況の確認方法

- Unityの進捗表示とConsoleを確認します。
- Python学習中はepoch進捗を確認します。
- `TrainingArtifacts/Hard/Runs/日時/`で候補、評価棋譜、レポートを確認します。
- `Current`は評価・整合性確認・安全な置換が完了するまで変更されません。

### 4.4 中断方法

1. 可能なら処理完了まで待ってからUnityを閉じます。
2. 緊急時はPC-Aと同じ方法でUnityと、該当する`Training\train.py`のPythonだけを終了します。
3. `TrainingArtifacts/Hard/Current/human_policy_model.json`が従来のモデルのままであることを確認します。

Pythonは候補を一時ファイルへ書き、完成後に候補ファイルへ置き換えます。途中停止で壊れた候補がCurrentへ採用されることはありません。

### 4.5 再開方法

1. Unityを再起動します。
2. コンパイル完了後、学習画面を開きます。
3. 同じ選択モードで`候補を学習して40局評価`を押します。

Hardは中断したepochからではなく、現在の正常なCurrentを起点として新しいRunsフォルダーで最初からやり直します。中断したRunsフォルダーは記録として残します。

### 4.6 結果の確認方法

- `Runs/日時/report.json`で勝率と採否を確認します。
- 不採用ならCurrentは変更されません。
- 採用なら、旧CurrentがAdoptedに保護され、新モデルもAdoptedへ保存された後、Currentが安全に更新されます。
- Unity再起動後にもCurrentが読み込めることを確認します。

## 5. PC間で行ってはいけない操作

- 学習中の`TrainingArtifacts`を同期しない。
- PC-AのNormalフォルダーへPC-BのHard成果を上書きしない。
- PC-BのHard CurrentへPC-AのNormalモデルをコピーしない。
- 2台から同じプロジェクトフォルダーを開かない。
- 学習中に5ryujin-5へモデルを移さない。
- WebGL Buildや本番公開を学習作業と同時に行わない。

モデルを5ryujin-5へ移す作業は、学習停止、評価合格、SHA-256確認、バックアップ完了後に別工程として実施します。
