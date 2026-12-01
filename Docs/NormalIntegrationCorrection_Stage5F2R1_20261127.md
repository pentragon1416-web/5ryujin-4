# 五竜陣 Normal AI強化 第5-F-2-R1段階 完了報告

- 作業日: 2026年11月27日
- 対象: PC-A `C:\Users\pentr\5ryujin-4` / Normal AI
- 作業範囲: 予備評価分岐契約の修正、隔離単体検証、監査、報告
- 結論: 第5-F-2-R1の合格基準を満たした。第5-F-3の再実施は、明示承認を条件として可能と判断する。
- 未実施: 第5-F-3の再開、第5-F-4、実operations、実学習、本評価、正式対局、実モデル更新、負荷測定、Build、公開

## 1. 作業開始前の整合性確認

第5-F-3停止報告書、不合格証跡、不合格再現コード、第5-F-2完了ソース、新監査基準157件、重要成果物及び安全ゲートを読取り確認した。開始を妨げる不一致はなかった。

- 第5-F-3停止報告書SHA-256: `0C2AE830A48E442A2F1CE2A98003959159BB06D540F5A72D9F616A0026AC54B2`
- 不合格probe XML SHA-256: `2EDDCAC89C25C9C05B02C8E081BB8A023887BC53532417AC4D1BB483FA06A660`
- 不合格再現コードSHA-256: `F5B0044ED463F5D0AC404B7CC01A360C8AD3D0416AE506F60B2446DDE359CCED`
- 第5-F-3新監査基準SHA-256: `8E93EF0450DEDB453D950472BD67D822A8CB1A738B5F0E8AB431A2FCC9504166`
- 157件照合: 変更0、欠落0
- Champion、Checkpoint、実行用Normalモデル: 同一SHA `934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E`
- `iteration_state.json`: SHA `1D34B11CC0F7BEA0401B7823A419DF332E9D0998BA3AFDEC6650706AC0E34579`、完了50回、次seed 30610
- 正式予備20局面SHA: `98296A858C62BD0966E0E2152C30B5D12C52D50CB8BC0D25D35BDF20A14E02CD`
- 正式確認100局面SHA: `03F84E5F0A6939C8A8CB5A6F4D3B8EF731E0E54FCB12A430B5794BAC5389923D`
- 旧24局面SHA: `C8FAD8DD46D0A6F5E3F0E4C06443E4AA0EF366D21C89504CF50793423E48DE26`
- 実学習開始禁止ゲート: `RealExecutionEnabled == false`、隔離operations以外を拒否
- 開始時のUnity、Python、学習関連プロセス: 稼働なし

## 2. 欠陥の根本原因

統合オーケストレーターが15工程を固定順で走査していた一方、予備評価結果が「正常通過」「正常不合格」を表す永続的な分岐契約として保持されていなかった。そのため、予備得点率が55%未満でも後続の確認評価工程へ進んだ。

加えて、旧契約ではoperationsの成功可否及び文字列メッセージが中心で、20組の完全性、異常件数、suite・seed・探索条件、判定SHAをオーケストレーター自身が再検証する仕組みが不足していた。正常不合格を処理失敗と区別して後続のCheckpoint・transaction・completionへ進める明示状態も不足していた。

## 3. 修正内容

### 3.1 型付き予備評価契約

既存の `NormalEvaluationState` により、未実施、実行中、正常通過、正常不合格、中断、異常終了を区別する。今回追加したvalidatorは、operationsの通過フラグや文言を信用せず、`PairedEvaluationSummary` から承認済み判定エンジンで結果を再計算し、返却された型付き判定とSHAが一致する場合だけ確定する。

確定前に次を検証する。

- 予備評価が予定20組かつ完了20組であること
- 不完全ペアが0であること
- seedが20件で重複しないこと
- 異常対局、違法手、探索失敗、モデル失敗、fallback、異常終了が0であること
- 候補・現Champion・suite・seed manifest・探索profileのID及びSHAが固定値と一致すること
- 判定状態が `PreliminaryPassed` 又は `PreliminaryFailed` の正常完了であること
- 判定記録SHAが再計算結果と一致すること

### 3.2 分岐の永続化

`NormalPreliminaryBranchSnapshot` と安全ファイルrepositoryを追加した。評価identity、得点、組数、異常件数、判定状態、判定SHA、分岐及びsnapshot SHAを保存する。再開時は保存値を照合して同じ分岐へ戻り、欠落・破損・差替え・identity不一致を自動推測せず安全停止する。同一内容の再保存は冪等、異なる内容での二重確定は拒否する。

### 3.3 分岐処理

- 正常不合格: 確認評価及び統計採用判定を `NotRequired` とし、Checkpoint、transaction、completion、進捗確定、postflightへ進む。
- 正常通過: 確認評価開始前に評価ID、通算attempt、α、候補SHA、suite ID/SHA、seed manifest SHA、正式探索profile SHAをbindingとして固定する。
- 中間50組では採用不可とし、確認100組の完全終了後だけ既存の正式採否判定へ進める。
- αのSHA文字列化はカルチャー非依存とし、環境差によるbinding SHAの変動を防止した。

## 4. 変更ファイルとSHA-256

| 種別 | ファイル | 変更前 | 変更後 | 理由 |
|---|---|---|---|---|
| 変更 | `Assets/Scripts/AI/Training/NormalIntegratedLearningPipeline.cs` | `761D4185F0FF436A6FA1EA18A48885B2E0BA822949EE74B1793C59D4F3C099FC` | `2D5B082A119D5149CF5FF1469AA6D8217284A806D6424E2101194EC0ADD68C01` | 型付き検証、永続分岐、NotRequired、確認binding |
| 変更 | `Assets/Scripts/AI/Training/NormalEvaluationSuiteRegistry.cs` | `14E76F7271966783A6EC6CBE42E36C8BE2633F8545C84EBCA8669F722A60B065` | `E27DA6D4CD62FBB70F29494F1D1750F28896BCFA28CAAA17C2C1686225D74C61` | suiteの未実行放棄と実行後放棄を区別 |
| 新規 | `Assets/Scripts/AI/Training/NormalPreliminaryBranchPersistence.cs` | - | `B0681B60ECE6F785E8B782A26E16AA4D25BC75C4E541D59D7D77BB2BBF69803E` | 予備判定の永続化・破損検出 |
| 新規 | 同 `.meta` | - | `FE7D163BDFBBCE8423F110082F7A582A081872A7A8F60D2A4B674A5E3B270143` | Unity管理情報 |
| 変更 | `Assets/Tests/EditMode/AI/NormalIntegratedLearningPipelineTests.cs` | `83A43EDF81F648B91B5C96CC7E49E62DCA5CB510D2D8F82576C8C605940D87C7` | `2B398DDFAEB63D21FD0DADFC3437F57BC6BFDC30A1D782FB26DFCB3154016832` | 既存22テストのfake operationを型付き契約へ適合。期待値の削除・緩和なし |
| 新規 | `Assets/Tests/EditMode/AI/NormalIntegrationStage5F2R1Tests.cs` | - | `979E72B9E5C4E75D563D7B693CB9CA3860D4E24B768BB46DD7BF9E0F43DBA29A` | R1専用27テスト |
| 新規 | 同 `.meta` | - | `58AD5C863CDE34409CB9A2D1AB0E05F94D969113EDA4647779B784A5905D5791` | Unity管理情報 |

製品側の変更は上記3ファイルだけである。Checkpoint判定エンジン、採用基準、正式ルール、モデル、正式suite、学習進捗は変更していない。

## 5. 修正後の15工程分岐フロー

| 順 | 工程 | 予備正常不合格 | 予備正常通過 |
|---:|---|---|---|
| 1 | ReadOnlyPreflight | 実行 | 実行 |
| 2 | AcquireSingleRunLease | 実行 | 実行 |
| 3 | ReserveEvaluationSuites | 実行 | 実行 |
| 4 | PrepareSelfPlayWork | 実行 | 実行 |
| 5 | GenerateAndValidateSelfPlayArtifacts | 隔離模擬 | 隔離模擬 |
| 6 | GenerateCandidate | 隔離模擬 | 隔離模擬 |
| 7 | ValidateCandidate | 実行 | 実行 |
| 8 | RunPreliminaryPairs | 20組完了を検証し、不合格を永続確定 | 20組完了を検証し、通過を永続確定 |
| 9 | RunConfirmationPairs | `NotRequired`、呼出0 | binding・α予約後に100組完了まで実行 |
| 10 | DecideAdoptionStatistics | `NotRequired`、Champion不採用 | 100組完了後だけ既存AND条件で判定 |
| 11 | DecideCheckpoint | 第5-D条件で独立判定 | 第5-D条件で独立判定 |
| 12 | PrepareBoundTransaction | 実行 | 実行 |
| 13 | ExecuteBoundTransaction | 隔離模擬transactionを1回確定 | 隔離模擬transactionを1回確定 |
| 14 | FinalizeCompletion | completion・進捗を1回確定 | completion・進捗を1回確定 |
| 15 | ReadOnlyPostflight | 実行 | 実行 |

## 6. 予備正常不合格時の処理

得点率55%未満かつ20組が正常完了した場合、確認評価呼出、中間50組、確認100組、α予約・消費、確認attempt増加、確認seed使用をすべて0とした。Championは正常不採用となる。一方、CheckpointはChampion採否から独立して既存第5-D条件で判定する。

予約済み確認suiteは、実行されていない事実を保持した `AbandonedBeforeStart` とし、実行済みとは記録しない。工程9・10は未完了ではなく `NotRequired` となる。その後のtransaction、completion、進捗、postflightは正常経路として実行し、完了済み反復の再確定は拒否する。

## 7. 予備正常通過時の処理

得点率55%以上かつ完全な20組の場合だけ確認評価へ進む。確認評価開始前に評価ID、開発通算attempt、予約α、候補SHA、suite、seed manifest、正式探索profileを固定する。中断時は同じattempt・同じαを再使用し、新しい予約を増やさない。中間50組からの採用要求及び100組未満からの採用は拒否する。

最終採用条件は変更していない。確認100組完了後に、得点率55%以上、95%信頼区間下限50%超、片側p値が予約α未満、安全条件のすべてをANDで満たす必要がある。

## 8. α管理

- 予備不合格: α予約0、消費0、確認attempt増加0
- 予備通過: 確認評価開始直前に1回だけ予約
- 中断再開: `Interrupted` の同一receiptを再開し、attemptとαを維持
- binding不一致又は別評価IDへの付替え: 拒否
- 完了済み反復の再実行: 拒否

長期式 `alpha_n = 0.05 / [n(n+1)]` 及び既存台帳の方式は変更していない。

## 9. suite管理

状態を `Reserved`、`Running`、`Completed`、`AbandonedBeforeStart`、`AbandonedAfterStart` に分離した。予備不合格時の未使用確認suiteは `AbandonedBeforeStart` として使い切り、再利用を禁止する。開始後の放棄は `AbandonedAfterStart` として区別する。候補・suite・seed・profileのbinding不一致は安全停止する。正式suiteの実使用状態は変更していない。

## 10. Checkpoint管理

既存第5-Dエンジン及び最大5世代を変更していない。専用試験で次を確認した。

- 48.75%: Checkpoint維持
- 50%: Checkpoint更新候補
- 51.25%: Checkpoint更新候補
- 55%未満でもChampion不採用とCheckpoint判定を別扱い
- 世代5で次更新が必要な場合: Championから再出発
- 親モデルID又はSHA不一致: 異常として更新禁止

すべて隔離オブジェクト上の判定であり、実Checkpointは変更していない。

## 11. 中断・再開管理

- 保存直前中断: 判定を未確定のまま再実行し、完全な入力から一度だけ確定
- 保存直後中断: 保存済みsnapshotとSHAを読み、再計算・差替えせず同じ分岐へ復帰
- 不合格分岐中断: 確認評価・αなしでCheckpoint以降へ復帰
- 通過分岐中断: 同一評価ID、attempt、α及びbindingで確認評価へ復帰
- snapshot欠落・破損・identity不一致: 自動推測せず安全停止
- 同一予備判定、Checkpoint、completion、進捗の二重確定: 拒否

## 12. 元の不合格再現テスト

第5-F-3で失敗した条件を `PreliminaryFailure_MustNotInvokeConfirmationEvaluation` として残し、削除・緩和・除外せず再実行した。

- 予定1、実施1、合格1、不合格0、未実施0
- 確認評価呼出: 0
- 結果: 合格

## 13. 新規修正専用テスト

必須22項目に加え、放棄状態の区別、型付き判定欠落、seed binding不一致、確認開始前binding、実作業禁止ゲートの5項目を追加した。

- 予定27、実施27、合格27、不合格0、未実施0
- 証跡: `TestResults/Stage5F2R1_20261127/stage5f2r1-dedicated-final3.xml`
- 証跡SHA-256: `66E44344157F99852D3C3B1C8AF1584896234469CF0A0459E41FCA06D5437574`

## 14. 第5-F-2専用回帰テスト

- 予定22、実施22、合格22、不合格0、未実施0
- 既存期待値の削除、緩和、除外なし
- 証跡: `TestResults/Stage5F2R1_20261127/stage5f2-regression-final2.xml`
- 証跡SHA-256: `97E530AB2C616A5E01411DAFFB77C39BA3029AF53D40B8BBA01EBB9088B97A08`

## 15. Unity EditMode全件

- 予定280、実施280、合格280、不合格0、未実施0、skip 0
- コンパイルエラー: 0
- 証跡: `TestResults/Stage5F2R1_20261127/editmode-all-final.xml`
- 証跡SHA-256: `9A3C79666F75867B01E4EC4309A14F275475C87529D19F4FD30D6CFDAD2D41B5`

## 16. Python全件

- 予定7、実施7、合格7、不合格0、未実施0
- 実行環境: Unity 2022.3.62f3同梱 Python 3.7.4
- 証跡: `TestResults/Stage5F2R1_20261127/python-tests-final.log`
- 証跡SHA-256: `860FCFE63C8CC1ADE754768242A5B38C699C3113D02237D98651D4B3EFA1873F`

通常の `python` コマンドはPC-Aで利用できなかったため、Unity同梱Pythonを用いた。テスト内容は7件すべて合格したが、第5-F-2報告時のPython 3.13環境との実行環境同一性は未確認である。

## 17. 保護対象SHA-256照合

第5-F-3の157件基準を権威ある親基準として作業後に照合した。

- 親基準157件: 不変154、承認済み変更3、欠落0、想定外差分0
- 重要成果物7件: 変更0
- Champion、Checkpoint、実行用Normalモデル: 変更0
- `iteration_state.json`: 変更0
- 正式予備20、正式確認100、旧24局面: 変更0
- 実学習開始0、正式評価実行0、実モデル更新0
- 比較証跡: `TestResults/Stage5F2R1_20261127/Evidence/comparison_against_stage5f3_157.csv`
- 比較証跡SHA-256: `6EDBB0E743EDA3B525353F62E8FAF6C91C673DE5B1268E873E89FB3D8A6441C9`

既存の124件、133件、157件の監査基準は上書きしていない。157件の現在値に承認済み新規4件を加えた161件の新基準を別途作成した。

- 新監査基準: `TestResults/Stage5F2R1_20261127/AuditBaseline/stage5f2r1_audit_baseline.csv`
- 件数: 161
- SHA-256: `BEF4A0A08F402EEDF1B9157425FD1ECD2503C75501DFE1FFA85CDFFEAB7BCAE4`

## 18. 未解決事項及び残存リスク

1. 今回は隔離operationsだけの単体検証であり、実SelfPlayRunner、実Python学習、正式ペア評価、実モデル保存、実進捗管理との接続は未実装・未確認である。
2. 第5-F-3の15工程総合、transaction全停止点、復元中再中断、長時間安定性及び負荷測定は再開していない。R1修正後の総合保証には第5-F-3全計画の再実施が必要である。
3. 実電源断耐性、実ディスク容量枯渇、実処理でのCPU・メモリー限界は未確認である。
4. 通常Python 3.13環境が現時点で利用できず、今回はUnity同梱Python 3.7.4で回帰確認した。Python環境差の確認は次の承認済み検証時に必要である。
5. `NormalPreliminaryBranchRepository` の実永続パスへの接続は実operations未実装のため未実施である。今回確認したのは安全ファイルrepositoryと隔離模擬経路である。

## 19. 第5-F-3再実施の可否

**条件付きで可能**と判断する。条件は次のとおり。

1. 本報告書及び証跡について明示承認を得ること。
2. 第5-F-3を最初から再実施し、停止後の残りだけを合格扱いしないこと。
3. 今回追加した元不合格再現テストを必須回帰として維持すること。
4. 第5-F-3開始前に新161件監査基準と重要成果物を再照合すること。
5. 実operations、実学習、本評価、実モデル更新は引き続き無効のままとすること。

根拠は、原因に対応する分岐契約を型・SHA・永続状態で修正し、予備不合格時の確認評価0、α0、attempt増加0、二重進捗0を専用試験で確認し、既存22件、Unity全280件、Python全7件が合格し、想定外の保護差分が0件だったためである。

## 20. 報告書及び証跡保存場所

- 報告書: `Docs/NormalIntegrationCorrection_Stage5F2R1_20261127.md`
- 証跡ルート: `TestResults/Stage5F2R1_20261127/`
- 新監査基準: `TestResults/Stage5F2R1_20261127/AuditBaseline/`
- SHA比較・重要成果物照合: `TestResults/Stage5F2R1_20261127/Evidence/`

報告書SHA-256は保存後に算出し、完了報告で提示する。
