# 五竜陣 Normal AI強化

## 第5-F-3段階「模擬総合再検証」完了報告書

- 作業日: 2026年11月28日
- 対象: PC-A `C:\Users\pentr\5ryujin-4` / Normal AI
- 証跡: `TestResults/Stage5F3_Revalidation_20261128/`
- 検証範囲: 隔離模擬総合検証、障害注入、Python環境調査、隔離負荷測定、報告
- 実施していない作業: 実operations接続、第51回学習、正式評価、正式対局、実候補生成、実Champion・Checkpoint・実行用モデル・実進捗更新、正式suite使用状態変更、第5-F-4、Build、公開、同期

## 0. 最終結論

第5-F-2-R1修正後の実装について、第5-F-3模擬総合再検証を最初から実施し、**必須567件を567件実施、567件合格、不合格0件**とした。条件付きの正式評価相当8並列は、1・2・4並列で結果同一性、安全性及び処理量改善を確認できたため、指示の「必要に応じて」に該当せず、NotRequiredとして未実施1件に分離した。未実施項目を合格件数には含めていない。

特に、前回不合格だった`PreliminaryFailure_MustNotInvokeConfirmationEvaluation`は最初に1/1件合格し、予備不合格時に確認評価、α予約・消費、確認attempt増加、確認seed使用がいずれも0のまま、Checkpoint判定、transaction、completion、進捗確定、postflightまで正常完了することを確認した。

第5-F-3模擬総合再検証自体は**合格**と判定する。ただし、現在は隔離模擬operationsだけであり、実SelfPlayRunner、実Python学習、正式ペア評価、予備判定repositoryの実永続パス、実モデル保存、実進捗、正式suite割当、実環境preflightは未接続である。このため、**第5-F-4及び第51回学習へ直接移行することは不可**とする。次は、本報告書19.3の独立した実operations接続・隔離検証工程について明示承認を得る必要がある。

製品ソース、既存テスト、実モデル、実進捗、正式suite、既存学習成果は変更していない。新規作成したプロジェクト内コードは第5-F-3検証専用テスト1ファイルとUnity生成metaだけである。

## 1. 作業開始前の整合性確認

### 1.1 報告書、監査基準及び前段証跡

| 対象 | 指定又は前段値 | 確認結果 |
|---|---|---|
| 第5-F-2-R1報告書 | `3855020A21AD12721F009D25443119E3624EF4607AB5C1751071281023AEE4B9` | 一致 |
| 新監査基準161件 | `BEF4A0A08F402EEDF1B9157425FD1ECD2503C75501DFE1FFA85CDFFEAB7BCAE4` | 一致 |
| 元の不合格再現 | 1/1 | 前段証跡一致、今回も1/1合格 |
| 第5-F-2-R1専用 | 27/27 | 前段証跡一致、今回も27/27合格 |
| 第5-F-2回帰 | 22/22 | 前段証跡一致、今回も22/22合格 |
| Unity EditMode前段 | 280/280 | 前段証跡一致 |
| Python前段 | 7/7 | 前段証跡一致。今回Python 3.13.17で7/7再実施 |

開始前の161件照合は欠落0、長さ差0、SHA差0だった。第5-F-2-R1完了状態との不一致はなかった。

### 1.2 重要成果物

| 対象 | SHA-256 | 結果 |
|---|---|---|
| Champion `TrainingArtifacts/champion.json` | `934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E` | 一致・変更なし |
| Checkpoint `symmetric_training_checkpoint.json` | 同上 | 一致・変更なし |
| 実行用Normalモデル | 同上 | 一致・変更なし |
| `iteration_state.json` | `1D34B11CC0F7BEA0401B7823A419DF332E9D0998BA3AFDEC6650706AC0E34579` | 一致・完了50回・次seed 30610 |
| 正式予備20局面 | `98296A858C62BD0966E0E2152C30B5D12C52D50CB8BC0D25D35BDF20A14E02CD` | 一致・変更なし |
| 正式確認100局面 | `03F84E5F0A6939C8A8CB5A6F4D3B8EF731E0E54FCB12A430B5794BAC5389923D` | 一致・変更なし |
| 旧24局面 | `C8FAD8DD46D0A6F5E3F0E4C06443E4AA0EF366D21C89504CF50793423E48DE26` | 一致・変更なし |

実学習禁止ゲートは`NormalIntegratedLearningPipeline.RealExecutionEnabled == false`、設定側も`RealExecutionEnabled = false`で、非隔離operationsは作業開始前に拒否する。開始時及び終了時にUnity、Python、学習関連プロセスの残存は0件だった。

## 2. 15工程の総合検証結果

対象工程は次の15工程である。

1. ReadOnlyPreflight
2. AcquireSingleRunLease
3. ReserveEvaluationSuites
4. PrepareSelfPlayWork
5. GenerateAndValidateSelfPlayArtifacts
6. GenerateCandidate
7. ValidateCandidate
8. RunPreliminaryPairs
9. RunConfirmationPairs
10. DecideAdoptionStatistics
11. DecideCheckpoint
12. PrepareBoundTransaction
13. ExecuteBoundTransaction
14. FinalizeCompletion
15. ReadOnlyPostflight

各工程について、正常呼出順、工程状態、呼出回数、1回だけの模擬中断後の再開位置、確定成果を検証した。

| 検証 | 予定 | 実施 | 合格 | 不合格 | 未実施 |
|---|---:|---:|---:|---:|---:|
| 各15工程で1回中断し再開 | 15 | 15 | 15 | 0 | 0 |
| 各15工程で異常結果を返し安全停止後に再開 | 15 | 15 | 15 | 0 | 0 |
| 完了済み反復の再実行拒否 | 1 | 1 | 1 | 0 | 0 |
| 同一反復の再入・同時起動拒否 | 1 | 1 | 1 | 0 | 0 |

中断・異常時はleaseが解放され、再開後のcompletionと進捗確定はいずれも1回だけだった。ReadOnlyPostflightで異常となった場合は、それ以前に安全確定済みのcompletionと進捗を取り消さず、再開時にも二重確定しないことを確認した。

## 3. 採用・不採用の分岐別結果

| 分岐 | 結果 |
|---|---|
| 予備正常不合格 | 合格。確認評価0、α0、attempt増加0、確認seed使用0、Champion不採用、Checkpoint独立判定、suiteはAbandonedBeforeStart、確認2工程はNotRequired、transaction以降は正常完了 |
| 予備通過・最終不合格 | 合格。100組完了後だけ統計判定し、Championを更新せずCheckpointを独立判定 |
| 最終合格・模擬Champion採用 | 合格。隔離モデル・隔離台帳だけを更新し、実モデル更新0 |
| 最終不合格・模擬Checkpoint更新 | 合格。Champion採否とCheckpoint判断を分離 |
| Champion及びCheckpoint維持 | 合格 |
| Checkpoint世代上限によるChampion再出発 | 合格。世代6を作らずChampion系列の世代0へ戻す |

最優先回帰`PreliminaryFailure_MustNotInvokeConfirmationEvaluation`は1/1件合格した。追加の専用検証でも、予備20組、得点率55%未満、異常0、判定SHA及びbindingを検証したうえで、確認評価・中間50組・最終100組・α・attempt・確認seedを一切使用せず、正常不採用として最後まで完了した。

予備判定repositoryについて、保存直前、保存直後、分岐途中の中断・再開、欠落、破損、operationsの通過フラグと実データの矛盾、seed binding不一致を検証した。保存済み判定の無断再計算や差替えは拒否された。

## 4. 自己対戦・候補・評価の模擬検証結果

既存回帰と今回の専用検証を合わせ、次を確認した。

- 自己対戦100 workのIDとseed 30610～30709は一意で、完了済み成果はSHA・条件一致時だけ再利用する。
- 未完了workだけを再実行し、成果SHA、seed又は探索条件が変わった成果は停止する。
- 学習用探索profileと正式評価profileのfingerprintは異なり、混在を拒否する。
- Python候補生成工程は途中状態を候補として復元せず、検証済み自己対戦データから工程全体を再実行する。
- 候補ID、親モデルID/SHA、モデル自己検証情報の不一致を拒否する。
- 予備20組、確認中間50組、確認最終100組を区別し、中間50組だけでは採用しない。
- 不完全ペアは集計・採用不可で、片局中断時は同じpair ID・suite・seedで2局を再実行する。
- suiteとseedは候補結果を見る前に予約し、候補ごとに使い切る。予備不合格時の未使用確認suiteは実行済みにせずAbandonedBeforeStartとする。
- 実候補生成、正式対局、正式suite使用及び実学習は0件だった。

## 5. 統計判定の境界試験結果

承認済みのAND条件を変更せず、次の境界を確認した。

| 条件 | 期待動作 | 結果 |
|---|---|---|
| 予備得点率55%未満 | 正常不合格 | 合格 |
| 予備得点率55% | 確認評価開始 | 合格 |
| 予備得点率55%超 | 確認評価開始 | 合格 |
| 予備19組以下、不完全ペア | 判定拒否 | 合格 |
| 最終得点率55%未満 | 不採用 | 合格 |
| 最終得点率55%以上 | 他条件も満たす場合だけ採用 | 合格 |
| 95%区間下限50%未満又は50% | 不採用 | 合格 |
| 95%区間下限50%超 | 他条件へ進む | 合格 |
| 片側p値が予約α未満 | 他条件も満たせば採用 | 合格 |
| p値が予約αと等しい又は上回る | 厳密な`p < alpha`を満たさず不採用 | 合格 |
| 異常対局あり | 採用・Checkpoint更新禁止 | 合格 |
| 中間結果からの採用要求 | 拒否 | 合格 |
| 評価終了後の追加局要求 | 拒否 | 合格 |

得点率55%は単独採用基準ではなく、100組完全終了、得点率、95%区間、片側検定、安全条件のすべてを満たす必要がある。

## 6. α権威台帳の検証結果

`alpha_n = 0.05/[n(n+1)]`について、通算1、5、10、20、50、100、200の数値を確認した。通算番号はChampion変更でリセットせず、確認評価開始前にevaluation IDへ1回だけ予約する。

- 予約前の確認評価開始: 拒否
- 同一評価の中断再開: 同一予約を再使用し、二重消費0
- Completed又はAbandoned予約: 再利用拒否
- 同じ通算番号の別評価ID・別候補への付替え: 拒否
- rollback後: α権威台帳をtransactionのrollback payloadに含めず、消費状態を維持
- 権威台帳とミラーの不一致、欠落、破損: 自動推測せず安全停止
- 累積α: n回まで`0.05*n/(n+1)`で、無期限上限0.05以下

α二重予約、二重消費、誤再利用はいずれも0件だった。

統計的保証が成立する条件は、pair定義を結果前に固定すること、pair間が設計上十分独立であること、帰無仮説下で符号交換可能であること、完全pairのみ使用すること、結果後の追加局を行わないことである。いずれかを満たさない場合は保証成立扱いにせず、監査警告を記録する。

## 7. 検出力監査の検証結果

### 7.1 発動と警告

通算1、5、10、20、40、60で監査が発動し、Champion変更後も履歴を維持した。真の得点率65%、100組、1勝1敗率45.5%の基準仮定で実装式を再計算した。

| 通算n | α | 実装予測検出力 | 補足報告書 | 差（ポイント） | 判定 |
|---:|---:|---:|---:|---:|---|
| 1 | 0.025 | 98.6433% | 98.64% | +0.0033 | 80%以上 |
| 5 | 0.001666667 | 88.4009% | 88.40% | +0.0009 | 80%以上 |
| 10 | 0.000454545 | 78.1366% | 78.14% | -0.0034 | 警告 |
| 20 | 0.000119048 | 65.8452% | 65.85% | -0.0048 | 2回連続未達なら再設計要求 |
| 40 | 0.0000304878 | 51.6057% | 記載なし | ― | 警告継続 |
| 60 | 0.0000136612 | 44.0168% | 記載なし | ― | 警告継続 |

共通4点の最大差は0.0049ポイントだった。補足報告書はBootstrap-tail近似、実装監査は正規近似95%下限を使うため境界で差が出るが、80%判定及び再設計要求への影響はない。運用上は実装値を記録する。

基準仮定の期待情報pair数はfloor(54.5)=54、理論最小p値は`2^-54 = 5.55×10^-17`で、上表のαへ到達可能である。観測1勝1敗率が増え、期待情報pair数に対する最小p値が予約α以上になる場合は、直ちに組数再設計案を要求する。

評価組数の自動変更は禁止され、警告又は2回連続未達は提案作成だけを発動する。対象候補の結果を見る前に条件version、組数、suite、seedを固定し、別途承認を得る必要がある。

## 8. Checkpoint系列管理の検証結果

第5-Dの既存条件を変更していない。

- 48.75%: Checkpoint維持
- 50%及び51.25%: 条件を満たす場合のCheckpoint更新候補
- 55%未満のChampion不採用とCheckpoint判断を分離
- ChampionとCheckpointが同一の世代0: 正常
- Championと異なるCheckpoint: 親ID/SHA及び世代1～5が連続する場合だけ正常
- 世代6、世代飛越し、親ID/SHA不一致: 拒否
- 世代上限で更新が必要な場合: 旧系列を再利用せずChampionから再出発
- Champion更新後: 新Championを世代0として旧Checkpoint系列を切り離す
- 異常対局、不完全評価、モデル・suite・評価契約不一致: Checkpoint更新禁止

不正なCheckpoint更新は0件だった。

## 9. 10役割transaction障害注入の結果

対象はChampion、実行用Normalモデル、Checkpoint、統合状態、`iteration_state.json`、採用台帳、Checkpoint台帳、αミラー、suite台帳、completion台帳の隔離模擬10ファイルである。実ファイルは使用していない。

| 停止位置 | 予定 | 実施 | 合格 | 結果 |
|---|---:|---:|---:|---|
| Prepared直後 | 1 | 1 | 1 | 全更新前へrollback |
| 1～10件目の各置換直後 | 10 | 10 | 10 | 1～9件目は全更新前、10件目は全SHA一致後として更新後へcommit-forward |
| 全SHA検証直後 | 1 | 1 | 1 | 検証済み更新後へcommit-forward |
| 正常Committed後の再Recover | 1 | 1 | 1 | 更新後のまま冪等 |

completion IDは`iteration ID | transaction ID | decision SHA | after-set digest`に束縛され、after-set digestの対象にcompletion自身を含めないため循環参照しない。異なる内容で同一transaction ID、誤ったcompletion ID、after-set不一致は停止した。未検出の混在状態は0件だった。

## 10. 復元中の再中断試験結果

| 検証 | 予定 | 実施 | 合格 | 不合格 |
|---|---:|---:|---:|---:|
| backup 1～10件目の各復元直後に再中断 | 10 | 10 | 10 | 0 |
| 全backup復元後に再中断 | 1 | 1 | 1 | 0 |
| 同一Recoverの反復 | 1 | 1 | 1 | 0 |
| state、plan、bindingの各欠落 | 3 | 3 | 3 | 0 |
| state、plan、bindingの各破損 | 3 | 3 | 3 | 0 |
| backup 1～10の各欠落 | 10 | 10 | 10 | 0 |
| completion ID不一致 | 1 | 1 | 1 | 0 |
| transaction ID再利用 | 1 | 1 | 1 | 0 |

各停止位置から再度Recoverすると、全件更新前又は検証済み更新後へ揃い、同じRecoverを再実行してもdigestは変化しなかった。journal、plan、binding又はbackupが欠落・破損した場合は自動推測せず停止した。

補助試験として、隔離10ファイルの子プロセスを8件目置換後に実際に強制終了し、さらに復元子プロセスを5件目復元後に強制終了した。再起動後は全10件が更新前へ復元され、再度Recoverしてもdigest不変だった。これはOSプロセス終了の補助証跡であり、PC-Aの実電源断、OS強制停止、ストレージ装置のwrite cache喪失を直接検証したものではない。

## 11. 二重処理防止の検証結果

次をすべて拒否又は冪等な無変更として処理した。

- 同一反復の再入、同時起動、完了後の再実行
- 同一transaction IDの再利用
- 同じ反復への異なるcompletion ID
- 同一予備判定の二重確定・差替え
- 同一Champion採用、Checkpoint更新、進捗確定の二重実行
- αの二重予約、二重消費、Completed/Abandoned予約の再利用
- 別evaluation ID、候補、suite、seedへの予約付替え

誤採用0、二重採用0、二重進捗確定0、α二重消費0、α誤再利用0だった。

## 12. 自己対戦相当負荷測定結果

固定ダミー入力、読取り専用モデル、隔離出力で、各条件を5分ウォームアップ後10分測定した。実対局、実MCTS、実学習、実候補生成は行っていない。

| worker | 完了work | 測定処理率/秒 | 最大比 | 平均system CPU | peak Private | 最小物理メモリー余裕 | 失敗/再試行 | 警告/停止 |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 16 | 42,479,796 | 47,667 | 100.0% | 57.79% | 755.46 MiB | 32.99% | 0/0 | 0/0 |
| 24 | 39,448,207 | 43,464 | 91.18% | 56.61% | 1,130.77 MiB | 34.88% | 0/0 | 0/0 |
| 31 | 38,154,299 | 41,792 | 87.68% | 56.57% | 1,461.40 MiB | 26.26% | 0/0 | 0/0 |

16並列が測定最大処理量で、かつ「最大処理量の95%以上を達成する最小の安全な並列数」を満たした。24及び31並列は処理量が低く、Private Bytesが増えたため推奨しない。

## 13. 正式評価相当負荷測定結果

各条件を5分ウォームアップ後10分測定した。正式suite、正式対局、実評価結果は使用していない。

| worker | 完了work | 測定処理率/秒 | 平均system CPU | peak Private | 最小物理メモリー余裕 | result digest | 失敗/警告/停止 |
|---:|---:|---:|---:|---:|---:|---|---:|
| 1 | 3,877,182 | 4,315 | 8.53% | 79.27 MiB | 35.52% | `569D15...E2F1` | 0/0/0 |
| 2 | 7,359,613 | 8,166 | 11.96% | 158.74 MiB | 35.97% | 同一 | 0/0/0 |
| 4 | 12,545,846 | 13,868 | 18.78% | 316.77 MiB | 39.02% | 同一 | 0/0/0 |

1・2・4並列のdigestは`569D15BEF8ACEA43AF9036BEA0351CDB9BEC1A0E97BF64D9122138B379FFE2F1`で一致した。4並列で結果同一性、処理量改善、メモリー余裕、失敗0を満たしたため、条件付き8並列はNotRequiredとした。

## 14. 長時間メモリー測定結果

短時間測定で最良だった自己対戦相当16並列を30分継続測定した。

- 実測時間: 1,801.644秒
- 完了work: 85,415,069、失敗0、再試行0
- 平均system CPU: 57.859%、平均対象process CPU: 45.322%
- peak Working Set: 888.83 MiB
- peak Private Bytes: 752.64 MiB
- Private Bytes傾き: -0.018 MiB/分。開始752.63 MiB、終了751.00 MiB
- Working Set傾き: +0.037 MiB/分、約2.20 MiB/時
- 後半処理率/前半処理率: 99.57%
- 最小利用可能物理メモリー: 11,979,235,328 bytes、35.18%
- 最小ディスク空き: 577,855,143,936 bytes、538.17 GiB
- memory/disk警告・停止: 0
- 最大隔離一時容量: 5,130,886 bytes
- transaction最大一時容量: 5,129,248 bytes

対象processのPrivate Bytes増加は観測されず、処理量低下も0.43%に留まった。一方、OS全体commit使用量は開始から終了まで増加し、回帰傾きは約2.07 GiB/時だった。対象processのPrivate Bytesは増えていないため、この増加を本ハーネスの漏えいとは断定できない。30分を超える実処理、Unity managed GC、他プロセスを含む夜間運用は未確認であり、実operations隔離検証で再測定が必要である。

Python GC counterは取得したがUnity managed GC量ではない。ページファイル使用はprocess pagefile bytesとOS commitで代替し、実ページファイルファイル使用量、page fault、ディスクqueue length、温度は未確認である。

## 15. 推奨並列数及び根拠

### 15.1 自己対戦相当

**推奨候補は16並列**とする。理由は、測定した16・24・31の中で最大処理量を示し、最大比100%、失敗0、30分継続でもPrivate Bytes増加なしだったためである。現行統合設定の31並列は今回変更していない。実SelfPlayRunner接続後に実探索・実モデル読込・実保存を使う隔離再測定を行い、承認を得てから16又は別値へ固定する。

### 15.2 正式評価相当

**推奨候補は4並列**とする。1・2・4でdigestが一致し、4が最大処理量、peak Private 316.77 MiB、失敗0だった。正式ペア評価executorを接続した後、同じpair結果・集計SHAになることを隔離検証して最終確定する。

## 16. 推奨安全停止閾値及び根拠

実運用設定は今回変更していない。第5-F-4までの承認候補は次のとおりである。

| 資源 | 警告 | 安全停止又は投入停止 |
|---|---|---|
| CPU | 95%以上が5分継続し、処理量が安全基準の95%未満 | CPU率だけで実行中の原子的書込みを強制終了しない。新規work投入を止め、OS応答不能、失敗増加又は温度異常があれば安全点停止 |
| 物理メモリー | 利用可能20%未満 | 利用可能10%未満が60秒継続。又はPrivate Bytesが物理メモリーの1%/時（340,492,206 bytes/時、約0.317 GiB/時）超で増え続け、残工程中に余裕枯渇が予測される場合は新規work停止 |
| ディスク | `max(20 GiB, 次工程推定量×5 + transaction最大一時量)`未満 | 工程開始前に`max(10 GiB, 残工程推定量×3 + transaction最大一時量)`未満。容量取得失敗も開始禁止 |

模擬最大transaction約9.94 MiBと模擬残量を当てはめた場合、ディスク警告20 GiB、停止10 GiBが支配的だった。境界10条件は隔離値で全件合格し、実ディスクを満杯にしていない。実operationsでは次工程量・残工程量が変わるため、毎回preflightで再計算する。

長期保存はCドライブ総容量20%を予約し、各反復前及び週次に空き、1反復増加量、30日予測を記録する。Champion、Checkpoint系列、未解決transaction、rollback backup、権威台帳を容量整理の対象にしない。

## 17. Unity・Python全テスト結果

| 試験 | 予定 | 実施 | 合格 | 不合格 | 未実施 |
|---|---:|---:|---:|---:|---:|
| 最優先元不合格再現 | 1 | 1 | 1 | 0 | 0 |
| 第5-F-2-R1専用 | 27 | 27 | 27 | 0 | 0 |
| 第5-F-2回帰 | 22 | 22 | 22 | 0 | 0 |
| 第5-F-3再検証専用 | 76 | 76 | 76 | 0 | 0 |
| Unity EditMode全件 | 356 | 356 | 356 | 0 | 0 |
| Python回帰 | 7 | 7 | 7 | 0 | 0 |

Unity EditMode全件のdurationは277.8547618秒、skipped 0、コンパイルエラー0だった。第5-F-3専用76件は15工程中断15、15工程異常15、予備不合格完走、二重起動防止、transaction各停止点、復元中再中断、欠落・破損・ID不一致を含む。

全検証の重複を除いた管理表では、必須567件、条件付き1件、実施567件、合格567件、不合格0件、未実施1件、NotRequired 1件である。条件付き正式評価相当8並列は合格件数に含めていない。

### 17.1 Python実行環境

| 実行環境 | バージョン | SHA-256 | 状態 |
|---|---|---|---|
| `%LOCALAPPDATA%\Programs\Python\Python313\python.exe` | 3.13.17 64-bit | `7C2FC2B303A4EE3CC14CC17B47BC6E8BCA98C78792EDD123B846A560DA44B203` | 利用可能、7/7合格 |
| Python312 | 3.12.10 64-bit | `4D6F5F81A4BCA11191C4C7C6B43632694D0A4CE74E068619D8FDC161D469859A` | 利用可能 |
| Unity同梱 | 3.7.4 64-bit | `C8AB37ABFA5E91B9B15445D6B66DA646DDDBE76A041E2D6C9CEB5704BB1A444E` | 利用可能、学習要件3.10以上には不適合 |

`python`及び`python3`コマンドはWindowsAppsエイリアスへ解決し、Python313/312本体のディレクトリはPATHにない。現在の`py`ランチャーは3.13と3.12を認識する。第5-F-2-R1で3.13を使えなかった原因は、通常の`python`コマンド探索だけを行い、WindowsAppsエイリアスを選んだためである。インストール、PATH、libraryは変更していない。

`Training/requirements.txt`は外部依存行0で、学習コードはPython 3.10以上の標準libraryとローカルmoduleを使用する。第51回はPython 3.13.17の絶対パス、version、実行ファイルSHAをpreflightで固定し、PATHや`py`の既定選択へ依存しない方式を推奨する。

第50回までの正確な実行ファイルパスは過去反復記録に保存されていない。既存コードがLocalAppData配下の最大versionを選ぶため3.13使用が強く推定されるが、歴史的同一性は直接証明できず、未解決事項として残す。現在の3.13環境が7/7合格したことと、この未確認事項は区別する。

## 18. 保護対象SHA-256照合結果

第5-F-2-R1の161件監査基準に対する最終照合は、欠落0、長さ差0、SHA差0、**161/161不変**だった。5ryujin-5を含む既存監査対象にも差分はない。

- 最終比較: `TestResults/Stage5F3_Revalidation_20261128/Audit/stage5f3_final_audit_comparison.csv`
- 最終比較SHA: `67F9F3F37F6EBFC861EBE66D7AC3E678897C2CCBC510F0F44CFC5B0C114A9338`
- 今回完了状態の新監査基準163件: `TestResults/Stage5F3_Revalidation_20261128/Audit/stage5f3_completion_audit_baseline_163.csv`
- 新監査基準SHA: `0F6F6958EE46DB76B3B4DD5A21980C4FFC516B4A5C882F76094D1418D8C97AFA`

163件は旧161件をそのまま保持し、第5-F-3検証専用の次の2件だけを追加した。旧124件、133件、157件、161件の監査基準は上書きしていない。

| 新規検証ファイル | SHA-256 |
|---|---|
| `Assets/Tests/EditMode/AI/NormalIntegrationStage5F3RevalidationTests.cs` | `0EF010394F447B63432D0F544A4D8D16CFB8A56C3B483B394CD743EA574A9814` |
| 同`.meta` | `38060BDA6FF0E82E4D416DF3E344FFCF7EA7DD9C5E99511D4A1E76295ED4AAAA` |

製品ソース及び既存テストの変更は0件だった。

## 19. 未解決事項、実operations接続計画及び残存リスク

### 19.1 模擬検証と実処理の相違

| 項目 | 今回の模擬 | 未確認の実処理 |
|---|---|---|
| 自己対戦 | CPU/search相当計算、モデル読取り、隔離書込み | Unity実盤面、実MCTS、100局、実棋譜保存 |
| Python学習 | 7件回帰と合成データ | 第51回全データ、実epoch、実候補生成 |
| 正式評価 | 固定digest計算 | 正式suite、実対局、pair結果の決定性 |
| 保存 | 隔離10役割模擬ファイル | 実Champion等の実パス。ただし今回接続禁止 |
| メモリー | Python processのWorking Set/Private Bytes | Unity managed GC、実モデル複製、実対局ピーク |
| 障害 | 例外注入、隔離子process強制終了 | 実電源断、OS停止、ストレージwrite cache喪失 |
| ディスク | 隔離一時ファイル、模擬閾値 | 実棋譜・モデル・backup増加量、実ディスク枯渇 |

今回の模擬結果だけで実学習の安全性を保証してはならない。

### 19.2 旧経路と安全ゲート

旧40局評価、旧直接Champion更新、旧40%Checkpoint更新、未検証候補自動復元は、正式UI入口及び統合オーケストレーターから非到達だった。文字列検査だけでなく、呼出関係、`LegacyDirectPathInvocationCount == 0`、非隔離operationsの動的拒否、実作業報告時の停止を確認した。

旧private実装が残るリスクは、将来の保守変更で新入口から再接続される可能性である。削除すると既存保守・移行用途への影響調査が必要なため、今回は削除していない。実operations接続工程でも非到達テストを必須回帰とする。

### 19.3 第51回前の独立した実operations接続計画

今回、次の接続は実装・有効化していない。別工程として順番に進める。

1. 実環境preflightを読取り専用で接続し、PC-A、モデルSHA、50回・seed 30610、空き容量、Python固定環境、正式suite SHAを検査する。
2. 予備判定repositoryを、候補・iterationごとの専用永続パスへ接続する。安全置換、SHA、二重確定拒否、欠落・破損停止を隔離コピーで検証する。
3. 実SelfPlayRunner adapterを接続する。実正式成果領域ではなく隔離出力で1～少数局を実行し、work ID、seed、探索profile、再開、SHA、残存processを検証する。
4. 実Python adapterをPython 3.13.17絶対パス及び実行ファイルSHAに固定する。合成データと隔離出力だけで候補生成、異常終了、再実行、依存0を検証する。
5. 正式ペア評価adapterを正式suiteの読取り専用コピー又は承認済み隔離suiteで接続し、先後2局、pair ID、同一seed規則、50組中間非採用、100組最終だけの判定を検証する。正式suite使用状態は変更しない。
6. 実モデル保存adapterを隔離したChampion/Checkpoint/実行用モデルコピーへ接続し、10役割transaction全停止点を再実施する。
7. 実進捗adapterを隔離した`iteration_state.json`コピーへ接続し、completionとの一体確定、二重進捗拒否、rollback後のα維持を検証する。
8. 正式suite割当台帳を隔離コピーへ接続し、事前予約、使い切り、AbandonedBeforeStart/AfterStart、再利用拒否を検証する。
9. 実探索・実モデル読込・実保存に近い隔離負荷を16/4候補で再測定し、並列数と停止閾値の最終承認案を作る。
10. 全adapterを統合オーケストレーター以外から呼べないこと、RealExecutionEnabledが承認前にfalseのままであることを確認する。

接続工程の合格基準は、隔離出力だけで全正常系・障害系合格、実モデル・実進捗・正式suite使用状態の差分0、Unity/Python全件合格、実学習0、本評価0、実更新0、旧経路呼出0、復元不能0、残存process0である。

### 19.4 残存リスク

1. 実operationsは未実装・未接続であり、模擬adapterと実処理のI/O、時間、メモリー、例外様式の差が残る。
2. 30分では夜間・数日運用のOS commit、Unity GC、温度、ページファイル、ディスク待ちを確定できない。
3. 実電源断耐性は直接検証していない。
4. Python 3.13は現在利用可能だが、第50回の正確な実行ファイルは履歴上未記録である。
5. 現行設定の自己対戦workerは31のままで、今回の推奨16へは変更していない。
6. 実測A/B/Cが変われば検出力も変わる。n=10以降の基準仮定は80%未満なので、監査警告を運用し、組数変更は別承認とする。
7. 正式評価4並列の結果同一性は模擬digestであり、実対局の決定性は未確認である。
8. 旧private実装は残っており、将来の再接続をテストで防ぐ必要がある。

## 20. 次段階への移行可否及び根拠

### 20.1 第5-F-3模擬総合再検証

**合格**と判定する。

根拠は、前回欠陥の回帰、15工程、正常採用・不採用、統計境界、α、検出力、Checkpoint、10役割transaction、復元再中断、二重処理防止、安全ゲート、Unity/Python全件、負荷候補選定、161件保護監査がすべて合格し、誤採用、二重採用、二重進捗、α誤消費、復元不能、未検出混在、実学習、正式評価、実モデル更新がすべて0件だったためである。

### 20.2 実operations接続

**別途明示承認を条件として移行可能**と判断する。作業範囲は19.3の隔離接続・検証に限定し、実成果物への書込みと第51回開始を引き続き禁止する必要がある。

### 20.3 第5-F-4及び第51回学習

**現時点では移行不可**と判断する。実operations接続、予備判定repository実パス、Python固定preflight、実処理相当負荷、正式評価adapterの隔離検証が未完了だからである。これらが別工程で合格し、新しい監査基準を作成し、明示承認を得た後に第5-F-4開始可否を再判定する。

## 21. 証跡及び変更ファイル

### 21.1 主な証跡

- 全検証一覧: `TestResults/Stage5F3_Revalidation_20261128/validation-matrix.csv`
- 件数: `TestResults/Stage5F3_Revalidation_20261128/validation-counts.json`
- 最優先・R1・F2回帰: `PriorityRegression/`
- 第5-F-3専用: `IntegratedValidation/stage5f3-revalidation-dedicated-final2.xml`
- Unity全356件: `FullRegression/editmode-all.xml`
- Python 3.13全7件: `PythonEnvironment/`
- transaction・復元強制終了補助: `ForcedProcessTermination/`
- 統計比較: `Statistics/power-audit-implementation-comparison.json`
- 短時間・長時間負荷: `Load/`
- 最終SHA監査: `Audit/`
- 全証跡manifest: `TestResults/Stage5F3_Revalidation_20261128/evidence-manifest.csv`

### 21.2 新規検証コード

- `Assets/Tests/EditMode/AI/NormalIntegrationStage5F3RevalidationTests.cs`
- 同`.meta`
- `TestResults/Stage5F3_Revalidation_20261128/Load/isolated_load_harness.py`

検証専用コード以外の既存製品ソース、既存テスト、正式成果物は変更していない。

## 22. 停止事項

本報告書作成をもって第5-F-3模擬総合再検証を停止する。次の明示承認があるまで、実operations接続、第5-F-4、第51回学習、正式評価、正式対局、候補生成、Champion・Checkpoint・実行用Normalモデル・`iteration_state.json`・正式suite使用状態の変更を行わない。

本報告書のSHA-256は、保存完了後に本文外の完了報告で提示する。
