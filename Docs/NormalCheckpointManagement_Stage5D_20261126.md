# 五竜陣AI強化開発 第5-D段階 実装・検証報告書

- 作業日: 2026年11月26日
- 実装対象: `C:\Users\pentr\5ryujin-4`
- 参照専用: `C:\Users\pentr\5ryujin-5`
- 対象: Normal AI学習途中モデルの独立管理機能

## 1. 実装結果の概要

第5-D段階の範囲として、Normal AIのモデル状態、親子関係、Champion系列、連続更新世代及びCheckpoint更新可否を、既存学習処理から独立して判定する機能を追加した。

主な結果は次のとおりである。

- Checkpoint更新基準を設定可能な暫定50％として実装した。
- 連続更新世代上限を設定可能な暫定5世代として実装した。
- Champion、Checkpoint、Candidate、予備評価通過、確認評価不合格、正式採用条件合格、過去保存を別状態として定義した。
- 20組40局の予備評価、安全性、モデルID/SHA-256、局面群、探索プロファイル及びデータ真正性を確認してから判定する。
- 完了済み確認評価が提示され、候補得点率が50％未満の場合は、予備評価だけによるCheckpoint更新を禁止する。
- 正式採用条件合格とCheckpoint更新候補を別の値として同時に記録する。
- 判定器は純粋な計算だけを行い、モデル、`champion.json`、Checkpoint、進捗又は履歴を書き換えない。
- Unityコンパイルエラー0件、第5-D専用19/19件、EditMode全201/201件、Python 7/7件に合格した。
- 保護・参照対象104/104ファイルの作業前後SHA-256が一致した。

実際のモデル移行、Checkpoint更新、Champion更新、第51回学習、対局及び本評価は実施していない。

## 2. 変更ファイル一覧

今回の既存ファイル変更は0件である。次の新規ファイルだけを追加した。

| ファイル | 種別 | SHA-256 |
|---|---|---|
| `Assets/Scripts/AI/Training/NormalCheckpointManagement.cs` | 独立管理・判定実装 | `C92F452280C31CE5C1C99A4D2D3387F2B355982813443DF1E96D7C8E13BFB969` |
| `Assets/Scripts/AI/Training/NormalCheckpointManagement.cs.meta` | Unityメタデータ | 作業後バックアップ表に記録 |
| `Assets/Tests/EditMode/AI/NormalCheckpointManagementTests.cs` | 第5-D専用テスト | `2EB900E20ADAD01E3DD49F2D233875DE72795B7CB746894A58EBB396BCF93A2E` |
| `Assets/Tests/EditMode/AI/NormalCheckpointManagementTests.cs.meta` | Unityメタデータ | 作業後バックアップ表に記録 |
| `Docs/NormalCheckpointManagement_Stage5D_20261126.md` | 本報告書 | 作成後に算出し、作業完了報告で通知 |

次の既存処理は変更していない。

- `Assets/Editor/AI/IterativeLearningWindow.cs`
- `Assets/Scripts/AI/Training/NormalAdoptionDecision.cs`
- `Assets/Scripts/AI/Training/PairedEvaluationStatistics.cs`
- `Assets/Scripts/AI/Training/PairedEvaluation.cs`
- ゲーム本体、正式ルール、Easy、Hard

## 3. 変更クラス及びメソッド

### 3.1 状態及び記録

| クラス又は列挙型 | 役割 |
|---|---|
| `NormalManagedModelState` | 7種類のモデル状態を分離する。 |
| `NormalCheckpointAction` | Checkpoint更新、維持、Champion再出発、判定保留、異常禁止を分離する。 |
| `NormalModelEvaluationReference` | 評価ID、段階、ペア数、候補得点率、結果記録SHAを保持する。 |
| `NormalManagedModelRecord` | モデルID/SHA、生成日時、学習回数、親、開始時Champion、世代、状態、理由、保存先及び評価参照を保持する。 |
| `NormalCheckpointManagementSettings` | 更新基準、世代上限、必要予備ペア数及び条件バージョンを保持する。 |
| `NormalCheckpointEvaluationContract` | 予備局面群及び正式評価用探索プロファイルの固定値を保持する。 |
| `NormalCheckpointDecisionInput` | 判定に必要なモデル、集計済み評価、安全確認及び第5-C判定をまとめる。 |
| `NormalCheckpointDecisionRecord` | 判定条件、入力識別情報、世代、勝率、理由、正規化JSON及び記録SHAを保持する。 |

### 3.2 判定

`NormalCheckpointManagementEngine`に次を実装した。

- `SelectNextTrainingBase`
  - 現在のCheckpointを次の学習基点にできるか判定する。
  - 世代上限又はChampion系列変更時は最新Championを返す。
  - 実際のコピー又は更新は行わない。
- `Decide`
  - Checkpoint更新候補、維持、再出発、保留又は異常禁止を判定する。
- `ValidatePreliminary`
  - 20組40局、ID/SHA、局面群、探索プロファイル、完全性及び安全性を確認する。
- `ValidateConfirmation`
  - 提示された確認評価の独立性、安全性、ID/SHA及び50％未満の低下を確認する。
- `NormalCheckpointDecisionRecord.WriteNew`
  - 新規記録だけを書き出せる。既存ファイルの上書きを拒否する。
  - 今回の運用ファイルには使用していない。テストでは一時フォルダーだけを使用した。

## 4. モデル状態の管理方式

状態は次のように分離した。

| 状態 | 意味 | Champion更新 | Checkpoint候補 |
|---|---|---:|---:|
| `Champion` | 現行正式採用モデル | 更新済み状態 | 学習基点に使用可 |
| `Checkpoint` | 学習途中モデル | 不可 | 条件付きで使用可 |
| `Candidate` | 新規学習出力 | 不可 | 評価前は不可 |
| `PreliminaryPassed` | 予備評価通過 | 不可 | 条件を別途確認 |
| `ConfirmationFailed` | 確認評価不合格 | 不可 | Checkpoint条件を別途確認 |
| `FormalAdoptionCriteriaPassed` | 第5-Cの正式採用条件合格 | この状態だけでは不可 | 条件を別途確認 |
| `Archived` | 過去保存モデル | 不可 | 通常は不可 |

`FormalAdoptionCriteriaPassed`は判定結果であり、Championそのものではない。実際のChampion更新は今回のクラスに存在しない。

モデル記録は不変データとして扱う。同じ入力を再評価してもオブジェクト内部の世代を加算しない。過去モデルの保存先は`StoragePath`として記録できるが、モデルファイルの移動又は削除は行わない。

## 5. 学習途中モデル更新判定

### 5.1 更新候補となる条件

次をすべて満たす場合だけ`CheckpointUpdateCandidate`とする。

1. 予備評価が20組40局である。
2. 全ペアが正常完了している。
3. 候補得点率が50％以上である。
4. 違法手、探索失敗、モデル読込失敗、フォールバック及び異常終了が0件である。
5. Candidate及びChampionのID/SHAが評価記録と一致する。
6. 予備評価局面群ID/SHAが固定契約と一致する。
7. 探索プロファイルID/SHAが第5-Aの正式評価用条件と一致する。
8. 評価データの真正性及び完全性が呼出側で確認済みである。
9. Candidateの親が現在のCheckpointと一致する。
10. Candidateの世代が親世代+1で、最大5を超えない。

引き分けは第5-Cと同じく0.5点で得点率へ含める。したがって40局で表現できる得点率の最小刻みは1.25ポイントである。49％及び51％そのものは表現できないため、境界テストは最接近値48.75％、50.00％、51.25％を使用した。

### 5.2 更新しない条件

- 50％未満: `MaintainCheckpoint`
- 評価不足又は真正性未確認: `PendingInsufficientEvaluation`
- 異常、ID/SHA不一致、契約不一致又は系譜不一致: `UpdateProhibitedAbnormal`
- 世代上限又はChampion系列変更: `RestartFromChampion`
- CandidateとCheckpointが同一SHA: `MaintainCheckpoint`

### 5.3 確認評価による低下防止

確認評価がまだ存在しない通常のCheckpoint判定では、正常な予備評価を用いる。確認評価が既に存在する場合はその結果を無視しない。

- 確認評価が不完全なら判定保留とする。
- 確認評価に異常があれば更新禁止とする。
- 完了済み確認評価が50％未満ならCheckpointを維持する。
- 予備評価と確認評価の局面群及びシードの独立性も第5-Cの既存検査で確認する。

判定器が受け取るのは集計済み`PairedEvaluationSummary`だけである。確認評価の個別局面、棋譜又は着手を学習データへ渡す機能はない。

## 6. 世代管理方式

世代を次のように定義した。

- 世代0: 現行Championを学習系列の基点として扱う状態
- 世代1: Championから直接学習された候補がCheckpoint条件に合格した状態
- 世代2: 世代1 Checkpointから学習された候補が合格した状態
- 世代3: 世代2からの合格
- 世代4: 世代3からの合格
- 世代5: 世代4からの合格。連続更新の最終許可世代

Candidateの世代は親Checkpoint世代+1でなければならない。

- 更新合格時: 予定世代をCandidate世代とする。
- 更新不採用時: 現在のCheckpoint世代を維持する。
- 再評価時: 入力が同じなので予定世代も同じであり、重複加算しない。
- 中断・再開時: 判定器は状態を内部更新しないため、再開だけでは世代を加算しない。
- Champion更新時: 旧Champion系列を引き継がず、世代0へ戻す判定を返す。

## 7. 世代上限到達時の再出発方式

世代5のCheckpointが存在する場合、次の学習基点選択では`SelectNextTrainingBase`が最新Championを返す。次候補は新系列の世代1として扱う。

世代5を親とする世代6候補はCheckpoint更新候補にならない。`Decide`は`RestartFromChampion`を返す。

今回の実装は「どのモデルを基点にすべきか」という判定だけを行う。実モデルのコピー、Checkpoint置換、世代記録の永続化及び障害復元は実装していない。

## 8. 設定値及び判定条件

| 設定 | 暫定既定値 | 検証範囲 |
|---|---:|---:|
| Checkpoint更新基準 | 0.50 | 0.50～1.00 |
| 最大連続更新世代 | 5 | 1～100 |
| 予備評価ペア数 | 20 | 1～10000 |
| 条件バージョン | `normal-checkpoint-management-v1` | 空文字不可 |

判定記録には設定値と条件バージョンを直接保存する。将来既定値が変わっても、過去記録の意味は正規化JSONから復元できる。

正式採用基準は`NormalAdoptionDecisionRecord`の結果を参照するだけで、`NormalAdoptionDecisionSettings`を変更していない。有意水準配分にも変更を加えていない。

第4段階設計書には「2回連続で予備評価50％未満ならChampionへ戻す」という追加案がある。一方、今回の明示要件で設定可能な管理値は50％と5世代の2項目であり、連続不合格回数の永続管理は第5-Eの中断・再開管理とも関係する。このため第5-Dでは実装せず、未確定事項として残した。

## 9. 模擬データによる検証結果

第5-D専用テスト19件はすべて合格した。主な検証は次のとおりである。

- 7モデル状態の分離と必須メタデータ
- SHA-256形式及び不正設定値の拒否
- 48.75％不合格、50.00％合格、51.25％合格
- 不完全評価の更新禁止
- 異常評価の更新禁止
- モデルID/SHA不一致の更新禁止
- 局面群又は探索プロファイル契約不一致の更新禁止
- 世代1～5の定義及び世代6防止
- Champion更新時の再出発
- 同一入力再評価時の世代重複加算防止
- 完了済み確認評価40％時の更新禁止
- 正式採用条件合格とCheckpoint更新の分離
- 確認評価本体がない正式採用記録の拒否
- 真正性又は完全性未確認時の判定保留
- 判定JSON及びSHAの再現性
- 現行モデルファイルの読込互換性
- 既存自動採用及び更新APIへの非接続

テストは模擬モデル識別情報及び模擬集計データを使用した。既存モデルに対する更新操作は行っていない。

## 10. 既存モデルとの互換性

### 10.1 現在値

| 対象 | 確認結果 |
|---|---|
| `champion.json` ID | `policy-value-20261123_095119_171` |
| `symmetric_training_checkpoint.json` ID | Championと同一 |
| Champion SHA-256 | `934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E` |
| Checkpoint SHA-256 | Championと同一 |
| `iteration_state.json` | `completedIterations: 50`、変更なし |

現行JSONを既存`PolicyValueModel.Load`で読み込み、IDとSHAを確認する互換性テストに合格した。

### 10.2 世代履歴

既存`report.json`には候補勝率、Checkpoint更新有無及び40％基準は記録されている。しかし、第5-Dで必要な次の情報は過去記録に一貫して存在しない。

- 学習開始時Champion ID/SHA
- 明示的な親Checkpoint ID/SHA
- Championを基点とした連続世代番号
- 同一系列の開始及び終了を示す固定ID

したがって、過去50回から現在の連続世代数を推測で設定してはならない。

### 10.3 安全な移行案

実接続時は、既存3ファイルを直接拡張又は上書きせず、新しい管理記録を別ファイルとして作ることを推奨する。初回記録では、現在のChampionとCheckpointがID及びSHAとも同一であることを再確認し、Championを世代0の基点として新系列を開始する。

今回は移行ファイルを作成していない。

## 11. 第51回学習開始時の推奨基礎モデル

推奨は、現在の正式採用Champion `policy-value-20261123_095119_171`から再出発する方法である。

理由は次のとおりである。

1. 現在のCheckpointはChampionとID及びSHAが完全に同一であるため、学習内容の損失がない。
2. 既存履歴から連続世代数を確定できないため、Checkpoint継承として未知の世代を設定するより安全である。
3. 新しい管理方式を世代0から開始でき、親子関係を第51回以降は明確に記録できる。

既存Checkpointを継承する案も実体のモデルは同じだが、「未知の旧世代を継承した」という管理上の曖昧さだけが残り、利点がない。

これは次回開始時の推奨方針であり、第51回学習又は実際の再出発処理は今回実行していない。

## 12. Unity及びPythonテスト結果

| 検証 | 結果 | 時間 |
|---|---:|---:|
| Unityコンパイル | エラー0件 | 全テスト起動時に確認 |
| 第5-D専用EditMode | 19/19成功、失敗0、スキップ0 | 0.118秒 |
| Unity EditMode全件 | 201/201成功、失敗0、スキップ0 | 288.710秒 |
| 既存Python全件 | 7/7成功 | 1.868秒 |

Unityログ及び結果XMLはバックアップフォルダーに保存した。完全対局、自己対戦、本評価及び第51回学習は実行していない。

## 13. 保護対象ファイルのSHA-256確認結果

作業前に、第5-B-2終了時の保護・参照対象104ファイルを再計算し、104/104一致を確認した。作業後に同じ一覧を再計算した。

- 作業前: 104/104一致
- 作業後: 104/104一致
- 前後不一致: 0件
- 欠落: 0件
- 5ryujin-5への書込み: 0件

主要値は次のとおりである。

| 対象 | 作業前後SHA-256 |
|---|---|
| Normal実行モデル | `934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E` |
| `TrainingArtifacts/champion.json` | `934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E` |
| `TrainingArtifacts/symmetric_training_checkpoint.json` | `934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E` |
| `TrainingArtifacts/iteration_state.json` | `1D34B11CC0F7BEA0401B7823A419DF332E9D0998BA3AFDEC6650706AC0E34579` |
| 第5-C `NormalAdoptionDecision.cs` | `98C94EF42BF85744E6EF943CC4B33ED41436586535EEA4EA7B7202565A296DD5` |
| 既存自動更新 `IterativeLearningWindow.cs` | `33091E5CB71EC3739723EA56B89B5BF3EE8965369D128BACDA796193A239D6B8` |

正式評価用局面も固定値と照合した。

| 対象 | ファイルSHA-256 | 論理スイートSHA-256 | 局面数 |
|---|---|---|---:|
| 予備評価 | `98296A858C62BD0966E0E2152C30B5D12C52D50CB8BC0D25D35BDF20A14E02CD` | `A9531CA71F32E2AE2E4C8B9331A5F518E896A3D5EA756981BE61C78BEF33D5D1` | 20 |
| 確認評価 | `03F84E5F0A6939C8A8CB5A6F4D3B8EF731E0E54FCB12A430B5794BAC5389923D` | `6D5F1B4856A705ED65EBFC6675C48514680922FAFED81B571C96D39CB36368D0` | 100 |
| 旧Stage3-B-3回帰用 | `C8FAD8DD46D0A6F5E3F0E4C06443E4AA0EF366D21C89504CF50793423E48DE26` | 過去回帰用 | 24 |

次の存在しなかったHard用ファイルは、作業後も存在しない。

- `Assets/Resources/AI/hard_policy_value_model.json`
- `TrainingArtifacts/hard_champion.json`

## 14. バックアップ及び復元方法

作業前バックアップ:

`C:\Users\pentr\5ryujin-4\Backups\Stage5D_20261126_114239`

内容:

- 関連既存ソース、テスト及び参照報告書
- `protected_hashes_stage5d_before.csv`
- `protected_hashes_stage5d_after.csv`
- `protected_hash_comparison.csv`
- `evaluation_suite_hashes_after.csv`
- 第5-D専用及び全EditModeの結果XMLとUnityログ

既存ファイルは変更していない。第5-Dだけを取り消す場合はUnityを終了し、今回追加した実装・テスト各1ファイルと各`.meta`、本報告書を削除する。モデル、学習履歴、局面群又は進捗ファイルを復元する必要はない。

削除操作は今回行っていない。

## 15. 残存課題

1. 管理記録の永続化、中断・再開及び障害復元は未実装である。
2. 既存学習パイプライン及び自動更新処理には未接続である。
3. 過去50回の連続世代は必要情報不足のため確定できない。
4. 第4段階案の「2回連続50％未満でChampionへ戻す」は、永続状態の設計と合わせて判断が必要である。
5. 50％及び5世代は暫定値であり、第51回以降の記録に基づく再評価が必要である。
6. 実接続前に、管理記録ファイル名、原子的保存、署名対象、更新journal及び復元手順を確定する必要がある。
7. 正式評価用局面の結果を学習へ流用しないことを、接続段階でも維持する必要がある。

## 16. 第5-E段階への移行可否

第5-Dの独立実装及び検証は合格基準を満たしたため、第5-E段階の設計・実装へ進む技術的準備は整っている。

ただし、今回は第5-Eへ着手しない。第5-Eでは少なくとも次を別途扱う必要がある。

- 管理記録の原子的保存
- 中断・再開時の同一判定維持
- 障害時の復元
- 世代及び評価IDの重複登録防止
- Champion更新時の系列初期化journal

実学習パイプラインへの接続は、第5-F段階で安全性を確認するまで行わない。
