# 五竜陣AI強化開発

## 第5-B段階：先後交換ペア評価の実装・検証報告

- 実施日: 2026年11月26日
- 実装対象: `C:\Users\pentr\5ryujin-4`
- 参照専用: `C:\Users\pentr\5ryujin-5`
- 実施範囲: 第5-B段階の先後交換ペア評価、局面管理、記録・集計、単体・診断テストのみ
- 第5-A報告書SHA-256確認値: `0745393840FAEF75786535C54A5631AB1D8D174F5E1612E0B5C86BC61453E15F`
- 正式評価プロファイルSHA-256: `8B7E756430966B76F0B1BD4B8AEE5E3BCB770EE7A314B34702D723D88F74B638`

## 1. 実装結果の概要

第4段階設計と第5-A段階の探索プロファイル分離を利用し、先後交換した2局を必ず1組として扱う独立した評価機能を実装した。

- A局: 候補モデルがPlayer 1、現行モデルがPlayer 2
- B局: 現行モデルがPlayer 1、候補モデルがPlayer 2
- 組内で開始局面、評価シード、正式評価プロファイル、正式ルール、終了条件を共通化
- 1組を並列処理の単位とし、A局、B局は同じ作業者内で順番に実行
- 完了順にかかわらず、結果をペア番号順に保存
- モデルファイルのパス、モデルID、SHA-256を事前検証し、不一致時は代替モデルへ切り替えず停止
- 予備評価と確認評価の局面群を用途で分離
- 中間確認は確認スイートの先頭部分、最終確認は同じスイート全体として同じペアIDを維持可能
- 対局記録、組別CSV、集計JSON、評価マニフェストの新規保存機能を追加

新機能は既存の`ModelEvaluationRunner`、自動採用、学習進捗更新へ接続していない。本評価、完全対局、第51回学習は実行していない。

## 2. 変更ファイル一覧

既存ソースは変更していない。次の新規ファイルだけを追加した。

| ファイル | 内容 | 作業後SHA-256 |
|---|---|---|
| `Assets/Scripts/AI/Training/PairedEvaluationOpening.cs` | 開始局面の復元、検証、ハッシュ、局面スイート管理 | `52B443C2C1779583D4D13CF3AE038ADA7F690E4767C73E02264B5BA89A44D1DD` |
| `Assets/Scripts/AI/Training/PairedEvaluationOpening.cs.meta` | Unityメタデータ | `5FB4FA9DB6A61CE6D135D6F8306FAE05DF5264C6C1811363E818BA106D9C723F` |
| `Assets/Scripts/AI/Training/PairedEvaluation.cs` | モデル固定、ペア生成、対局器、記録、集計、保存 | `579845B2ABDE83E6CB04FD31CBD652652F4619FE3EA8E39B2826D4F75646290F` |
| `Assets/Scripts/AI/Training/PairedEvaluation.cs.meta` | Unityメタデータ | `072F8D337E32D1EF081B3E4A53766DDDA1E48FDAD40910EE3C6B3CD1599E7F61` |
| `Assets/Tests/EditMode/AI/PairedEvaluationTests.cs` | 第5-B専用EditModeテスト13件 | `B8968DE82049AF64A714F25EF401CAF03DE65E80EA7B1E654D1F72BEC0BFF6E7` |
| `Assets/Tests/EditMode/AI/PairedEvaluationTests.cs.meta` | Unityメタデータ | `90B8B01C7FC056FC5CB99085CE40206275EC274C012876678A6A623D85BABD98` |
| `Docs/NormalPairedEvaluation_Stage5B_20261126.md` | 本報告書 | 本文確定後に別途算出 |

## 3. 変更クラス及びメソッド

### 局面管理

- `PairedEvaluationOpening`
  - コンストラクターで手順を正式ルールにより再生・検証
  - `Replay`: 評価開始状態を毎局新規復元し、状態SHA-256を再確認
- `PairedEvaluationOpeningSuite`
  - 局面ID、評価シード、完全一致局面、左右鏡像局面の重複を検出
  - 予備、確認、回帰専用の用途を保持
- `PairedEvaluationOpeningCase`
  - 1局面と1評価シードを不可分で保持

### モデル、予定、実行

- `PairedEvaluationModel.LoadVerified`
  - モデルパス、期待モデルID、期待SHA-256を検査して読み込む
- `PairedEvaluationModel.VerifyUnchanged`
  - 評価開始前後及び対局開始時にファイルSHA-256を再確認
- `PairedEvaluationDefinition`
  - 評価ID、評価段階、局面群、候補・現行モデル、正式プロファイルを固定
  - `PairCount`により中間確認を最終確認スイートの先頭部分として指定
- `CreatePairSpecifications`
  - 同じ局面・シードを持つA局、B局を生成
- `FormalPairedEvaluationGameExecutor.Execute`
  - 開始局面から正式評価用Normal AIを実行し、異常を明示して記録
- `PairedEvaluationRunner.Run`
  - 1ペア単位で並列化し、ペア内2局は順次実行

### 記録と集計

- `PairedEvaluationGameRecord`
  - 1局の設定、棋譜、勝敗、所要時間、5種類の異常フラグを保持
- `PairedEvaluationPairRecord`
  - 組内の席、局面、シード、モデル、プロファイル一致を再検査
- `PairedEvaluationResult`
  - 候補2勝、1勝1敗、2敗、先手時・後手時の勝数、得点、異常局数を集計
- `PairedEvaluationRecordWriter.WriteNew`
  - マニフェスト、対局JSONL、組別CSV、集計JSONを新規作成専用で保存

## 4. 先後交換ペア評価の実装内容

`CreatePairSpecifications`は各開始局面について次の2局を固定順で生成する。

| 席 | Player 1 | Player 2 | 局面・シード |
|---|---|---|---|
| A局 | 候補 | 現行 | 組内で共通 |
| B局 | 現行 | 候補 | 組内で共通 |

`PairedEvaluationPairRecord`は結果受領時にも次を照合する。

- 対局IDと席
- 開始状態SHA-256
- 評価シード
- 探索プロファイルSHA-256
- Player 1、Player 2のモデルSHA-256

不一致は例外として停止し、誤った組を集計しない。候補モデルと現行モデルは役割ごとに別の`PairedEvaluationModel`として保持するため、モデルIDが偶然同じ場合でも読み込みパスとSHAを記録できる。

正式評価プロファイルは`normal-runtime-v1`以外を拒否する。実設定は探索64回、深さ0、候補12、任意パス許可、序盤抽選0回である。

## 5. 評価開始局面の管理方法

開始局面は盤面を直接書き換えず、モデルと無関係な`GameMove`列を`GameRules`で先頭から再生して作る。これにより、使用済み駒、残存駒、手番、盤面、龍ID、マグネット、到達深度、連続パス数をゲーム本体と同じ処理で復元する。

登録時の検査は次のとおり。

- 全手が正式ルールの合法手である
- パス及び`td`を開始手順に含まない
- 期待手番が一致する
- 終局済みでない
- 両プレイヤーに通常配置の合法手が1手以上ある
- 状態、現在手番の合法手一覧、開始手順のSHA-256を算出する
- 完全一致及び左右鏡像の状態を同一の重複キーとして検出する
- 局面IDと評価シードの重複を拒否する

第3-B-3の24局面は設計資料には記録されているが、対象プロジェクト内に正式採用評価へ再利用できる局面スイート本体・実行コードは確認できなかった。設計方針に従い、第3-B-3局面を正式採用用へ流用せず、任意の事前確定手順を検証できる汎用実装を追加した。実運用する予備20局面、確認100局面のデータ自体は今回作成していない。

## 6. シード管理及び再現性の検証結果

- 各`PairedEvaluationOpeningCase`が固有の`MatchSeed`を持つ。
- A局、B局は同じ`MatchSeed`からそれぞれ新しい`DeterministicRandom`を生成する。
- 対局間、ペア間、スレッド間で乱数生成器を共有しない。
- 1ペアを1並列単位として、組内はA局、B局の順に実行する。
- 結果配列は並列完了順でなくペア番号順に固定する。

模擬対局では並列数1と3でペア順、勝敗、シード、集計が一致した。

さらに、同一の正式Normalモデルを候補・現行の両役へ割り当てた1手だけの診断を実施した。A局とB局で開始局面、シード、モデルが同じ場合、両局とも探索64回で同じ手を選択した。これは完全対局ではなく、1手後に診断用手数上限として異常終了を正しく記録するテストである。

モデルが異なる実評価では探索経路により乱数消費順が変わり得るため、A局とB局の全乱数呼び出し一致は保証しない。同じ条件を再実行した際の再現性と、先後交換した組全体で公平性を確保する設計である。

## 7. 評価結果の記録及び集計方法

`WriteNew`は出力先に次を保存する。

| ファイル | 内容 |
|---|---|
| `evaluation_manifest.json` | 評価ID、段階、ルール・乱数版、局面群、プロファイル全設定、両モデルのID・パス・SHA |
| `evaluation_games.jsonl` | 各局の局面、シード、席、モデル、棋譜、勝敗、時間、異常フラグ |
| `pair_results.csv` | 組ごとの候補先手得点、後手得点、勝数、合計得点、妥当性 |
| `summary.json` | 2勝、1勝1敗、2敗、先後別勝数、合計得点、異常局数 |

既存ファイルへの追記・上書きは拒否する。Stage 5-Eで中断・再開を設計するまでは、部分結果を既存評価へ混在させない。

各対局には次を記録する。

- 評価ID、ペアID、対局ID
- 開始局面ID、開始手順SHA、状態SHA
- 評価シード
- 先手・後手モデルID、読み込み先、SHA-256
- 探索プロファイルID、SHA-256
- 勝者、終了理由、総着手数、全棋譜、探索完了回数
- 経過秒数
- 違法手、探索失敗、モデル読込失敗、フォールバック、異常終了

ゲームルール上、通常の引き分け状態は存在しない。将来、勝者なしの正常結果が追加された場合も候補0.5点として記録できる。異常局は`InvalidGameCount`へ必ず加え、集計から無言で除外しない。

## 8. Unity及びPythonテスト結果

### 最終結果

| 検証 | 結果 | 証跡 |
|---|---:|---|
| Unityコンパイル | エラー0件 | `TestResults/Stage5B_20261126/editmode-complete.log` |
| EditMode全件 | 152/152成功、失敗0、スキップ0 | `editmode-complete-results.xml` |
| 第5-B専用 | 13/13成功 | `paired-complete-results.xml` |
| Python全件 | 7/7成功 | `unittest discover`、2.102秒 |

EditMode全件の所要時間は284.578秒、第5-B専用は1.988秒だった。

専用テストで確認した項目:

- モデルID、パス、SHAの厳密一致及び不一致拒否
- 開始手順の合法性、手番、状態・合法手ハッシュ
- パス、Touchdown、不正手順の排除と、生成局面が未終局であることの確認
- 完全一致・鏡像重複、ID・シード重複の検出
- モデル担当だけを先後交換すること
- 組内の局面、シード、プロファイル一致
- 予備・確認スイートの用途混在防止
- 中間確認が最終確認の先頭部分となり、同じペアIDを持つこと
- 並列数を変えた模擬結果の再現性及び保存順
- 2勝、1勝1敗、2敗、先手・後手別集計
- 異常フラグを持つ局を除外せず異常局として集計すること
- 保存4ファイルの内容と上書き防止
- 正式MCTSによる1手診断で探索64回、同一条件の選択手一致

既存の`Assets/Scripts/MdMap.cs:434`に自己代入の警告`CS1717`が1件ある。第5-B以前から存在し、対象ファイルのSHA-256は作業前後で同一である。今回の新規ファイルにコンパイル警告はない。

## 9. 既存学習機能への影響

次の既存ファイルは変更していない。

- `IterativeLearningWindow.cs`
- `ModelEvaluationRunner.cs`
- `SelfPlayRunner.cs`
- `SelfPlayRecord.cs`
- `NormalSearchProfile.cs`
- `TrainingMctsAgent.cs`
- Python学習コード

したがって、現行の自己対戦、学習途中モデル更新、自動採用、採用基準、進捗更新の動作は変わらない。新しい`PairedEvaluationRunner`を呼ぶ既存コードはなく、正式採用処理への接続は第5-Bでは行っていない。Easy、Hard、正式ルール、ゲーム本体にも変更はない。

## 10. 保護対象ファイルのSHA-256確認

### 確認結果

- PC-A保護対象: 既存33/33ファイルが作業前後で一致
- 参照専用5ryujin-5: 7/7ファイルが作業前後で一致
- 合計: 既存40/40ファイルに差分なし
- PC-Aで作業前に存在しなかった`Assets/Resources/AI/human_policy_model.json`: 作業後も存在しない
- 意図しない変更: 0件

主要確認値:

| 対象 | 作業前後SHA-256 |
|---|---|
| 第5-A報告書 | `0745393840FAEF75786535C54A5631AB1D8D174F5E1612E0B5C86BC61453E15F` |
| `NormalSearchProfile.cs` | `CDD9DFA1D8CAB401C996655A6AB9C98CBF4848407A2C22BC8EF887552D3958C5` |
| `ModelEvaluationRunner.cs` | `FBE950D14A8676EEC83B5DAE9D4013112F4A0F5404A7A5D520D491DF687D710B` |
| Normal実行モデル | `934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E` |
| `champion.json` | `934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E` |
| Normal checkpoint | `934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E` |
| `iteration_state.json` | `1D34B11CC0F7BEA0401B7823A419DF332E9D0998BA3AFDEC6650706AC0E34579` |
| `GameRules.cs` | `DB019895985177090EBF542BD4EB595594D9E316B43AFBE162C467AE53AF40C2` |
| 5ryujin-5 Normal実行モデル | `934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E` |
| 5ryujin-5 Hard実行モデル | `B5825385BDE1CE6CA951ED432536506E509AA4E9AA018CA5EFA172EE760487BE` |

Unityの`Library`及び本段階の`TestResults`にはテスト実行に伴う生成物があるが、モデル、学習履歴、棋譜、進捗管理ファイルではない。

## 11. バックアップ及び復元方法

作業前の参照ソース5ファイルを次へ保存し、コピー元とSHA-256が一致することを確認した。

`C:\Users\pentr\5ryujin-4\Backups\Stage5B_20261126_094500`

保存対象:

- `NormalSearchProfile.cs`
- `SelfPlayRunner.cs`
- `SelfPlayRecord.cs`
- `GameRules.cs`
- `GameState.cs`

既存ソースは変更していないため、第5-Bだけを復元する場合はUnityを終了後、今回追加した2つの実装ファイル、1つのテストファイルと各`.meta`、本報告書を削除すれば作業前状態へ戻る。モデル、checkpoint、`iteration_state.json`、学習履歴は復元操作の対象にしない。

## 12. 残存課題及び第5-C段階への移行可否

### 残存課題

- 第3-B-3の既存24局面スイート本体は対象プロジェクト内で確認できなかった。
- 予備評価用20局面、確認評価用100局面の正式データは未作成である。
- 局面品質の前進深度差、合法手数比、マグネット数差に対する数値閾値は未確定である。
- Bootstrap信頼区間、ペア無作為化検定、有意水準管理、採用判定は未実装である。
- 中断・再開、部分結果検査、`EVALUATION_COMPLETE.txt`は第5-E対象として未実装である。
- 異なる候補モデルを用いた完全対局の再現性は、本評価禁止のため未確認である。

### 移行判断

第5-Bの合格基準を満たしたため、第5-Cの統計的採用判定実装へ移行可能と判断する。

- コンパイルエラー0件
- EditMode 152/152成功
- Python 7/7成功
- 先後交換、局面・シード一致、モデル固定、集計、保存テスト成功
- 正式評価プロファイルの使用確認成功
- 1手診断で探索64回及び同一条件再現成功
- 意図しないフォールバック0件
- 保護対象40/40不変

ただし、本報告をもって停止し、第5-Cの統計判定、第5-Dの学習途中モデル管理、第5-Eの中断再開、本評価、完全対局、第51回学習には着手していない。
