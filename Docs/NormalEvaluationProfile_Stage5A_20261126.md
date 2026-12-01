# 五竜陣AI強化開発

## 第5-A段階：学習用・正式評価用探索プロファイルの分離実装報告

- 実施日: 2026年11月26日
- 実装対象: `C:\Users\pentr\5ryujin-4`
- 実運用参照対象: `C:\Users\pentr\5ryujin-5`（読み取りのみ）
- 参照設計書SHA-256: `9E94BE0E825A26163A023AC06C80AD0B229AE292A47329BF31A961E6D1C4E93D`
- 実施範囲: 第5-A段階のプロファイル分離、単体・診断テスト、保護確認のみ

## 1. 実装結果の概要

Normal AIの探索設定を、次の2用途としてコード上で区別した。

1. 自己対戦学習用`training-exploration-v1`
2. 正式採用評価用`normal-runtime-v1`

自己対戦学習用は既存画面の設定値を受け取り、従来どおり任意パス禁止、序盤20手の訪問回数抽選、到達度・干渉評価有効で動作する。正式採用評価用は、5ryujin-5のNormal実運用に合わせて64回、深さ0、候補12手、任意パス許可、序盤抽選なしへ固定した。

プロファイルの用途を間違えてファクトリーへ渡すと例外で停止する。正式採用評価ではPolicy/Valueモデルを必須とし、モデルなしの従来MCTSへ意図せずフォールバックしない。

現行の`ModelEvaluationRunner`、勝率55%の自動採用処理、学習途中モデル40%更新、`iteration_state.json`更新処理は変更していない。新しい正式評価プロファイルは追加済みだが、後続のペア評価へはまだ接続していない。

## 2. 変更ファイル一覧

### 新規

| ファイル | 内容 |
|---|---|
| `Assets/Scripts/AI/Training/NormalSearchProfile.cs` | 不変の探索プロファイル、設定SHA、用途別エージェントファクトリー |
| `Assets/Scripts/AI/Training/NormalSearchProfile.cs.meta` | Unityメタデータ |
| `Docs/NormalEvaluationProfile_Stage5A_20261126.md` | 本報告書 |

### 変更

| ファイル | 内容 |
|---|---|
| `Assets/Scripts/AI/Agents/TrainingMctsAgent.cs` | 検証用の読み取り専用プロパティ2個を追加。探索ロジックは不変 |
| `Assets/Editor/AI/IterativeLearningWindow.cs` | 自己対戦エージェントを学習用プロファイル経由で生成し、設定とSHAを将来のreportへ記録 |
| `Assets/Tests/EditMode/AI/TrainingMctsAgentCompatibilityTests.cs` | プロファイル分離、設定一致、混在防止、深さ0、実モデル診断テストを追加 |
| `Assets/Tests/EditMode/AI/ParallelLearningStage4Tests.cs` | 第45回時点の固定期待値を、保護済みの第50回現状へ更新 |

`ParallelLearningStage4Tests.cs`は最初の全テストで唯一失敗した既存テストである。実装不具合ではなく、現在の`completedIterations=50`、`nextSeed=30610`、第50回championに対して、テストが第45回の値を期待していた。進捗・モデルは変更せず、テスト側だけを現状へ合わせた。

## 3. 変更クラス及びメソッド

### `NormalSearchProfile`

- `CreateTrainingExploration`
  - 画面の探索回数、深さ、候補数と、既存の序盤抽選手数を受け取る。
  - 任意パス禁止、到達度・干渉評価有効を固定する。
- `FormalAdoptionEvaluationV1`
  - 実運用準拠の固定プロファイルを返す。
- `CanonicalSettings`
  - 全設定を順序固定の`name=value`形式で表す。
- `SettingsSha256`
  - 上記設定文字列のSHA-256。評価記録で設定の同一性を確認できる。

### `NormalSearchAgentFactory`

- `CreateTrainingAgent`
  - `TrainingExploration`だけを受け付ける。
- `CreateFormalEvaluationAgent`
  - `FormalAdoptionEvaluation`だけを受け付ける。
  - evaluatorがない場合は`ArgumentNullException`で停止し、フォールバックしない。
- `RequireKind`
  - 用途の混在を検出する。

### `TrainingMctsAgent`

- `ExplorationConstant`
- `AllowVoluntaryPass`

上記は検証用の読み取り専用公開値であり、探索処理や既存フィールドの値を変更しない。

### `IterativeLearningWindow`

- `CreateTrainingSearchProfile`
  - 既存UI設定と`SelfPlaySamplingMoveCount=20`から学習用プロファイルを作る。
- `CreateTrainingAgent`
  - `NormalSearchAgentFactory.CreateTrainingAgent`を使うよう変更した。
- `IterativeLearningReport`
  - `selfPlaySearchProfileId`
  - `selfPlaySearchProfileKind`
  - `selfPlaySearchProfileSettings`
  - `selfPlaySearchProfileSha256`

既存reportの読み込みクラスには必須項目を追加していないため、過去reportとの互換性を維持する。

## 4. 学習用探索プロファイル

第50回と同じ画面設定64/3/16を使う場合は次の値になる。

| 項目 | 設定 |
|---|---:|
| プロファイルID | `training-exploration-v1` |
| 種別 | `TrainingExploration` |
| MCTS探索回数 | 64 |
| 先読み深さ設定 | 3 |
| 候補手数 | 16 |
| 探索定数 | `sqrt(2)` |
| 任意パス | 禁止 |
| 序盤抽選 | 最初の20手 |
| 到達度評価 | 有効 |
| 到達干渉評価 | 有効 |
| Policy/Valueモデル | 既存どおり。初期baselineでは未指定を許可 |

この設定例のSHA-256は次のとおりである。

`62C2022B8F9E73465FEEAD98B71B650DEE5B42F4C58D63A2A95819040A48309B`

学習用の探索回数、深さ、候補数は既存どおり画面から設定できる。今回、学習率、epoch、自己対戦数、worker数、モデル選択、学習データ生成処理は変更していない。

## 5. 正式評価用探索プロファイル

| 項目 | 設定 |
|---|---:|
| プロファイルID | `normal-runtime-v1` |
| 種別 | `FormalAdoptionEvaluation` |
| MCTS探索回数 | 64 |
| 先読み深さ設定 | 0 |
| 候補手数 | 12 |
| 探索定数 | `sqrt(2)` |
| 任意パス | 許可 |
| 序盤抽選 | なし（0手） |
| 到達度評価 | 有効 |
| 到達干渉評価 | 有効 |
| Policy/Valueモデル | 必須。フォールバック禁止 |

設定SHA-256は次のとおりである。

`8B7E756430966B76F0B1BD4B8AEE5E3BCB770EE7A314B34702D723D88F74B638`

正式評価用設定は呼び出し側から個別変更できない。将来条件を変える場合は別IDの新プロファイルを追加し、過去記録と区別する。

## 6. 実運用探索との一致確認

### 6.1 設定値

5ryujin-5の`CpuMatchController.CreateAgent`のNormal分岐は、モデル読込成功時に64回、深さ0、候補12手を指定する。`MctsAgent`の既定値により任意パス許可、ルート抽選0である。到達度・干渉評価は明示的に有効である。

新しい`normal-runtime-v1`はこの値と一致した。5ryujin-5側のモデルなしフォールバックは深さ6だが、正式モデル比較でフォールバックを使用すると評価が成立しないため、新ファクトリーではモデルを必須として停止させる。

### 6.2 MCTS本体

PC-Aの`TrainingMctsAgent.cs`と5ryujin-5の`MctsAgent.cs`を行比較した。探索本体の相違はなかった。差は次だけである。

- クラス名とコンストラクター名
- 今回PC-Aへ追加した読み取り専用プロパティ2個
- 5ryujin-5側ファイル末尾に探索統計型が同居すること

したがって、合法手生成、候補生成・絞り込み、Policy/Value使用、同点時処理、パス、Touchdownの探索ロジックは一致している。

### 6.3 深さ0とモデル使用

`RunRollout`はevaluatorがある場合、`rolloutDepth`を見る前にValue予測を返す。深さ0は「探索しない」という意味ではなく、「モデルなしのランダムロールアウトを追加しない」という設定である。

実モデル、初期局面、シード`20261125`で正式評価用エージェントを1手だけ診断した。

- 探索完了回数: 64
- 選択手: `P orientation=2 at (30, 1)`
- 合法手: 一致
- 第3-Aの5ryujin-5側保存記録の初手: 一致
- evaluator: 第50回Normalモデルを使用
- フォールバック: 0件

完全対局は行っていない。

### 6.4 回帰確認

- Policy/Value・探索回数: 新規診断と既存`SelfPlayTests`で確認
- 任意パス・序盤抽選: 新規プロファイルテストおよび既存`SelfPlayTests`で確認
- Touchdown・即時勝利・防御: 既存のTD/SafeTouchdown/PreparedGoalテストで確認
- 正式ルール: `GameRulesTests`全17件成功
- モデル読込: champion/checkpointの埋め込み予測照合に成功

## 7. Unity及びPythonテスト結果

### 7.1 Unityコンパイル

- Unity: `2022.3.62f3`
- コンパイルエラー: 0件
- 今回の変更による警告: 0件
- 既存警告: `Assets/Scripts/MdMap.cs(434)`の自己代入警告1件。変更対象外

### 7.2 EditMode

最初の全件実行では139件中138件成功、1件失敗だった。失敗は第45回の環境値を固定した既存preflightテストであり、現状の第50回値へ更新した。

最終結果:

- 全139件
- 成功139件
- 失敗0件
- skipped 0件
- テスト時間246.767秒

主な内訳:

| テスト群 | 成功/全件 |
|---|---:|
| `TrainingMctsAgentCompatibilityTests` | 6/6 |
| `SelfPlayTests` | 30/30 |
| `SafeTouchdownChoiceRegressionTests` | 6/6 |
| `PreparedGoalDefenseRegressionTests` | 6/6 |
| `TdSafetyRegressionTests` | 6/6 |
| `GameRulesTests` | 17/17 |

結果ファイル:

- `TestResults/Stage5A_20261126/editmode-rerun-results.xml`
- `TestResults/Stage5A_20261126/editmode-rerun.log`

### 7.3 Python

Python 3.13で`Training/tests/test_training.py`を実行した。

- 全7件
- 成功7件
- 失敗0件
- 実行時間2.092秒

最初にWindowsの`py -3`を試したが、ランチャーへ既定Pythonが登録されておらず起動できなかった。その後、既存の`Python313/python.exe`を明示して全件成功した。コードや環境へのインストールは行っていない。

## 8. 既存機能への影響

### 変更していないもの

- 現行の`ModelEvaluationRunner`と序盤8手抽選
- 勝率55%の採用条件
- 学習途中モデル40%更新条件
- champion、checkpoint、実行用Normalモデル
- `iteration_state.json`
- 自己対戦数、worker数、epoch、学習率
- GameRules、Board、MdMapなどの正式ルール・ゲーム本体
- EasyおよびHardの処理・モデル
- 5ryujin-5の全ファイル

### 既存学習動作

自己対戦エージェントの生成経路はプロファイル経由へ変わったが、渡す値は従来と同じである。エージェントID、探索回数、深さ、候補数、任意パス禁止、序盤20手抽選、到達評価は維持した。全回帰テスト成功により、意図しない動作変更は確認されなかった。

### 記録形式

今後作られる反復reportへ学習用プロファイルID、種別、全設定、設定SHAが追加される。既存項目と進捗形式は変更していない。今回は学習を実行していないため、既存reportは変更されていない。

## 9. 保護対象ファイルのSHA-256確認

作業開始時に、計画変更3ファイル、計画新規3パス、保護対象・参照対象35ファイル、存在しないHard用パスを記録した。既存テストの第50回対応が必要と判明した時点で、そのテストも変更前にバックアップし、変更対象へ追加した。

作業後の結果:

- 保護対象・5ryujin-5参照対象35/35: SHA-256一致
- PC-Aの存在しないHard用モデル: 欠落のまま
- 正式採用モデル、checkpoint、進捗、学習履歴・棋譜: 不変
- 5ryujin-5: 変更0件
- 計画外の保護対象変更: 0件

主な不変ファイル:

| 対象 | SHA-256 |
|---|---|
| 第4段階設計書 | `9E94BE0E825A26163A023AC06C80AD0B229AE292A47329BF31A961E6D1C4E93D` |
| PC-A Normal実行モデル/champion/checkpoint | `934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E` |
| PC-A `iteration_state.json` | `1D34B11CC0F7BEA0401B7823A419DF332E9D0998BA3AFDEC6650706AC0E34579` |
| PC-A `ModelEvaluationRunner.cs` | `FBE950D14A8676EEC83B5DAE9D4013112F4A0F5404A7A5D520D491DF687D710B` |
| PC-A `GameRules.cs` | `DB019895985177090EBF542BD4EB595594D9E316B43AFBE162C467AE53AF40C2` |
| PC-A `train.py` | `0E9CC329621EDF76E9A8F9E3472AF55ECFDCD08131023AB51F8E917601634862` |
| 5ryujin-5 `CpuMatchController.cs` | `90E99D70729CB47177FA687E637640080683823CFD75BDDC4B6AAFB147FFBB62` |
| 5ryujin-5 `MctsAgent.cs` | `FA91362FA38F412F9F8FD9D118C67036BB493F989D6329E6E000B62C15171476` |
| 5ryujin-5 Normalモデル | `934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E` |
| 5ryujin-5 Hardモデル | `B5825385BDE1CE6CA951ED432536506E509AA4E9AA018CA5EFA172EE760487BE` |

変更ファイルの前後SHA:

| ファイル | 変更前 | 変更後 |
|---|---|---|
| `TrainingMctsAgent.cs` | `FC2B8CE4...D9FE5` | `6C137C1A...8C054` |
| `IterativeLearningWindow.cs` | `AC41A1C8...14F33` | `33091E5C...9D6B8` |
| `TrainingMctsAgentCompatibilityTests.cs` | `24F189C8...38B8E` | `A7DA824E...AD9C3` |
| `ParallelLearningStage4Tests.cs` | `EAEA63F3...E317` | `6B84D9A1...A6037` |
| 新規`NormalSearchProfile.cs` | なし | `CDD9DFA1...958C5` |
| 新規`.meta` | なし | `898B252A...D9DE6` |

省略表示は同じ行に記した完全SHAの先頭・末尾である。完全値は作業中の機械照合結果とバックアップで確認した。

Unityテストにより`Library`、`Logs`相当と`TestResults`には通常のテスト生成物が作られたが、保護対象ではなくモデル・学習履歴でもない。

## 10. バックアップ及び復元方法

バックアップ先:

`C:\Users\pentr\5ryujin-4\Backups\Stage5A_20261126_090231`

変更前の次の4ファイルを相対フォルダー構造のまま保存し、元ファイルとのSHA一致を確認した。

- `TrainingMctsAgent.cs`
- `IterativeLearningWindow.cs`
- `TrainingMctsAgentCompatibilityTests.cs`
- `ParallelLearningStage4Tests.cs`

復元する場合はUnityを終了してから、上記バックアップの4ファイルを同じ相対位置へ戻し、新規`NormalSearchProfile.cs`と`.meta`を削除する。その後、Unityコンパイルと全EditModeテストを実行する。モデル、checkpoint、進捗、学習履歴は復元操作の対象にしない。

## 11. 残存課題

- 正式評価プロファイルはまだ現行`ModelEvaluationRunner`へ接続していない。
- 20組の予備、50組の中間、100組の最終ペア評価は未実装である。
- Bootstrap、無作為化検定、有意水準管理は未実装である。
- 学習途中モデル50%、最大5世代の管理は未実装である。
- 正式評価結果へプロファイルSHAを保存する処理は、ペア評価のマニフェスト実装時に接続する必要がある。
- 5ryujin-5のモデルなしNormalは深さ6へフォールバックする。正式モデル比較では新ファクトリーがこれを禁止するが、公開ゲーム本体のフォールバック仕様自体は今回変更していない。
- この環境では`git`コマンドが利用できなかったため、差分管理はバックアップとSHAで行った。

## 12. 第5-B段階への移行可否

第5-Aの合格基準を満たしたため、第5-Bへ移行可能と判断する。

- コンパイルエラー0件
- 最終EditMode 139/139成功
- Python 7/7成功
- プロファイル分離・混在防止テスト成功
- 実運用設定との一致確認成功
- 深さ0、モデル使用、探索64回、初手診断成功
- 正式ルール、パス、序盤抽選、Touchdown回帰成功
- 保護対象35/35不変
- フォールバック0件

ただし、本報告をもって停止し、第5-Bのペア評価実装、自己対戦、第51回学習、長時間評価には着手していない。
