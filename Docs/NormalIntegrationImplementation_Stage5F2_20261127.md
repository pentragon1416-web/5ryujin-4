# 五竜陣 Normal AI強化

## 第5-F-2段階「統合実装」完了報告書

- 作成日: 2026年11月27日
- 対象: PC-A `C:\Users\pentr\5ryujin-4` / Normal AI
- 実装範囲: 統合実装、隔離模擬経路、単体テスト、障害注入接続点
- 未実施: 第51回学習、本評価、正式対局、実候補生成、実モデル更新、実進捗更新、正式suite使用状態変更、実負荷測定、Build、公開、第5-F-3

## 1. 結論

第5-F-2の統合実装は、許可範囲内で完了した。

- 第5-E安全管理を基礎に、第5-A～第5-Dを呼び出す15工程の統合オーケストレーターを追加した。
- オーケストレーターは第5-F-2では隔離模擬operationsしか受け付けず、実学習・正式評価・実モデル更新を検出すると停止する。
- 旧40局評価、旧直接Champion更新、旧40％Checkpoint更新、未検証候補自動復元のUI呼出を除去し、旧処理はprivate実装として残るが正式入口から到達不能とした。
- 開発全体通算`alpha_n = 0.05/[n(n+1)]`、早期検出力監査、suite使い切り、seed分離、Champion世代0、10役割一括transaction、単調α台帳、冪等復元を実装した。
- 第5-F-2専用22/22、Unity EditMode全253/253、Python全7/7が成功し、コンパイルエラーは0件だった。
- Champion、実行用Normalモデル、Checkpoint、`iteration_state.json`、正式20＋100局面、既存報告書は変更していない。

第5-F-3へは、明示承認を条件として移行可能と判断する。第5-F-3は隔離模擬総合検証に限定し、実学習・正式評価・実モデル更新を有効化してはならない。

## 2. 作業開始前の整合性確認

### 2.1 報告書

| ファイル | 確認SHA-256 | 結果 |
|---|---|---|
| `Docs/NormalIntegrationDesign_Stage5F1_20261127.md` | `5AD1071F757EC643C918ED00EF165642C617853F276393BBFCC0FE9CECCEA65A` | 一致 |
| `Docs/NormalIntegrationDesign_Stage5F1_Supplement_20261127.md` | `3C88B78019B5BD34AC030852C35DCCAB340FB36C98C682745E8A98F090BC09E4` | 指定値と一致 |

### 2.2 モデル、進捗、suite

- Champion: `policy-value-20261123_095119_171`
- Champion、`symmetric_training_checkpoint.json`、実行用`policy_value_model.json`のSHA-256はすべて`934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E`で一致した。
- `iteration_state.json`: 完了50回、次seed 30610、SHA-256 `1D34B11CC0F7BEA0401B7823A419DF332E9D0998BA3AFDEC6650706AC0E34579`。
- 予備20局面: `98296A858C62BD0966E0E2152C30B5D12C52D50CB8BC0D25D35BDF20A14E02CD`。
- 確認100局面: `03F84E5F0A6939C8A8CB5A6F4D3B8EF731E0E54FCB12A430B5794BAC5389923D`。
- 開始前保護124件: 欠落0、長さ差0、SHA差0。
- 開始前拡張133件: 欠落0、長さ差0、SHA差0。

重大な引継ぎ不整合はなかったため実装へ進んだ。

## 3. 承認事項8項目の反映

| No. | 承認事項 | 反映内容 | 状態 |
|---:|---|---|---|
| 1 | 長期有意水準 | Defaultを`0.05/[n(n+1)]`へ変更。Champion変更でリセットしない初期通算回数をregistryへ渡せる。早期監査1、5、10、20、以後20回を実装 | 完了 |
| 2 | seed管理 | 第51回30610～30709、正常確定後30710。正式評価seedとは統合設定上分離 | 完了 |
| 3 | Champion系列 | 承認Championを世代0とする権威状態と系譜検査を実装 | 完了 |
| 4 | 正式120局面 | 第51回用20＋100のID/SHAを設定へ固定。実使用状態は未変更 | 完了 |
| 5 | 第52回以降suite | 結果前予約、候補ごとのSHA使い切り、別候補への再利用拒否を実装 | 完了 |
| 6 | 統合管理 | 新統合状態・オーケストレーターを正式入口とし、UIの旧直接実行ボタンを除去 | 完了 |
| 7 | 負荷管理 | 31/4、メモリー20％警告・10％停止を設定へ記録。実測・最終確定は未実施 | 完了（暫定値） |
| 8 | 評価組数変更 | 完全20＋100組を強制。中間・不完全ペア採用拒否。自動組数変更を常にfalse | 完了 |

統計的保証条件として、結果前のペア定義固定、ペア間の十分な独立性、帰無仮説下の符号交換可能性、完全ペア限定、結果後追加局禁止を記録する型を追加した。条件不成立は監査結果に明示される。

## 4. 統合実装内容

### 4.1 読取り専用preflight

次を読取り専用で検査する。

1. 絶対パスがPC-A承認値と一致する。
2. 第5-F-1報告書2件のSHAが一致する。
3. Champion、Checkpoint、実行用Normalモデルの三者SHAが一致する。
4. Champion IDが承認値と一致する。
5. `iteration_state.json`が50回完了・次seed 30610である。
6. 予備20・確認100suiteのSHAが一致する。
7. 所有不明の統合lockがない。
8. Cドライブ空き容量を取得できる。

UIを開いた場合もこの検査だけを行い、実処理開始ボタンは無効化されている。

### 4.2 権威状態と系譜

`NormalIntegrationState`は、設定版、反復番号、完了回数、次seed、通算確認評価回数、Champion/Checkpoint系譜、completion/transaction/intent digestを保持する。実実行有効フラグは常にfalseである。

CheckpointとChampionが異なる正常状態は、Checkpoint世代1～5、親ID/SHA、現Champion系列が整合する場合だけ許可する。世代0はChampionと完全一致しなければならない。

### 4.3 自己対戦・候補・ペア評価の接続点

オーケストレーターは、自己対戦work準備、個別成果生成・検証、候補生成、候補検査、予備ペア、確認ペアを順序固定したoperations interface経由で呼ぶ。第5-Eの`NormalSelfPlayResumeLedger`、`NormalPairResumeLedger`、候補再生成方針を接続できる境界である。

今回、実`SelfPlayRunner`、Python、正式`PairedEvaluationRunner`を呼ぶ実operationsは作成・有効化していない。単体テストでは模擬operationsだけを使用した。

### 4.4 統計判定と検出力監査

- 得点率55％以上、Bootstrap 95％下限50％超、片側ペア検定`p<alpha_n`、安全条件のANDは維持した。
- Default αを開発全体通算`0.05/[n(n+1)]`へ変更した。累積は`0.05n/(n+1)`で0.05を超えない。
- 通算番号は統合状態から新Champion系列registryへ渡すため、Champion変更で1へ戻らない。
- 監査時点は1、5、10、20、以後20回ごとである。
- 真の得点率65％、検出力80％未満を警告とし、2回連続未達又は最小p到達不能で再設計案が必要となる。
- 組数の自動変更は実装上禁止した。
- 検出力は候補2勝、1勝1敗、候補0勝の分布から決定論的に見積もる。今回の監査計算は設計用近似であり、本評価結果ではない。

### 4.5 suite台帳

- suiteは候補結果を見る前に割り当てる。
- 同じsuite SHAを別候補へ割り当てない。
- 同じ反復・段階へ複数候補を割り当てない。
- Reserved→Running→Completedの順序を強制する。
- 完了又は放棄後の割当ID再利用を拒否する。

## 5. 統合オーケストレーターの処理フロー

正式入口の順序は次の15工程で固定した。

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

工程失敗、実作業フラグ、正式評価実行フラグ、実モデル更新フラグを1件でも検出すると停止する。予備20完全ペアと確認100完全ペアが揃う前の採用要求、又は中間結果からの採用要求を拒否する。leaseは例外時にも解放する。

## 6. 旧経路の非到達化

`IterativeLearningWindow`から次の呼出を削除した。

- `RunIteration()`
- `RunIteration(LegacyTrainingCheckpointPath)`

UIは統合安全状態と読取り専用preflight結果だけを表示し、「第51回学習は第5-F-4承認まで開始できません」という無効ボタンを表示する。旧実装本体は比較・将来削除判断のためprivateで残したが、UI及び統合入口からの呼出は0件である。専用テストが旧呼出文字列不在と統合入口参照を確認した。

## 7. transaction、completion、α管理

### 7.1 同一transactionの必須対象

隔離transactionは次の10役割をすべて含まなければ開始できない。

1. Champion
2. 実行用Normalモデル
3. Checkpoint
4. 統合状態
5. `iteration_state.json`
6. 採用台帳
7. Checkpoint台帳
8. αミラー
9. suite台帳
10. completion台帳

第5-F-2では、全対象パスが指定した隔離root配下でなければ拒否する。実ファイルに対するtransactionは実行していない。

### 7.2 循環参照を避けたID生成

1. completion等の共有メタデータを含まない論理payload集合とα権威receipt SHAから`intentDigest`を作る。
2. `iteration ID | transaction ID | decision SHA | intentDigest`からcompletion IDを作る。
3. completion IDを埋めた最終準備ファイルを作る。
4. 最終準備ファイルの実SHA集合から`afterSetDigest`を作る。
5. transaction ID、completion ID、intent digest、after-set digestを`binding.safe`へ保存する。

completion IDをafter-set digestから作らないため循環参照は生じない。復元時はbindingとplanのafter-set digestを再計算し、不一致なら停止する。

### 7.3 αをrollbackで再利用させない方法

α権威台帳はモデルtransactionのrollback対象に含めず、予約・中断・完了・放棄を追記専用eventとして安全保存する。transactionには権威eventのreceipt SHAとαミラーだけを含める。モデル更新がrollbackされても、権威台帳のCompleted/Abandonedは残り、同じ通算番号、候補、評価IDを再利用できない。

同じ評価のInterrupted→Reservedだけを再開として許す。Completed、Abandoned、別評価ID、別内容、同じ通算番号の二重予約を拒否する。

## 8. 復元及び二重更新防止

- transaction IDのjournalディレクトリ再利用を拒否する。
- completion IDは同じ内容なら冪等、異なる内容なら拒否する。
- 全対象が更新後SHAならCommitted、それ以外は全backupを更新前へ戻す。
- 復元で各backupを戻した直後及び全backup後に障害注入できる。
- 復元途中で再停止してもjournal、plan、binding、backupを保持し、再度同じRecoverを実行できる。
- backup欠落・破損、binding不一致、世代混在、completion不一致は自動推測せず停止する。
- 単一起動lease、resource key、operation ID、completion ID、α通算番号により二重採用、二重進捗、α二重消費を防止する。

単体テストでは、1件目置換後の停止、1件目backup復元後の再停止、その後の再復元を実行し、10対象がすべて更新前へ戻り、αCompleted eventだけは残ることを確認した。

## 9. seed管理と探索プロファイル

| 項目 | 実装値 |
|---|---:|
| 第51回自己対戦局数 | 100 |
| 自己対戦seed | 30610～30709 |
| 正常確定後の次seed | 30710 |
| 学習探索 | 64 / 深度3 / 候補16 / 序盤抽選あり |
| 正式評価探索 | 64 / 深度0 / 候補12 / 序盤抽選なし |
| 自己対戦並列候補 | 31 |
| 正式評価並列候補 | 4 |

設定検査は学習用と正式評価用のfingerprintが一致した場合に停止する。実負荷測定と最終並列数確定は行っていない。

## 10. 変更ファイル

### 10.1 既存ファイル

| ファイル | 変更理由 | 変更前SHA-256 | 変更後SHA-256 |
|---|---|---|---|
| `Assets/Editor/AI/IterativeLearningWindow.cs` | UIを統合安全入口へ切替え、旧実行ボタンを非到達化 | `33091E5CB71EC3739723EA56B89B5BF3EE8965369D128BACDA796193A239D6B8` | `51035AF803750BE7D6D6A01D50F793FF47CD1AE9785CFA8C1CCD799BA6CD54D6` |
| `Assets/Scripts/AI/Training/NormalAdoptionDecision.cs` | 通算`0.05/[n(n+1)]`とChampion非リセット開始番号 | `98C94EF42BF85744E6EF943CC4B33ED41436586535EEA4EA7B7202565A296DD5` | `04AA4B273CCF7065F399542B1BA7DBF711CA6D6340BE368B234FEAC595A7D492` |
| `Assets/Scripts/AI/Training/NormalRecoveryProgress.cs` | Completed α再利用と通算番号二重予約を拒否 | `24554A31A43BC2CC9AA7AF9E877D1831B9AEB4500C040D8F8A4CDA426B3F79EF` | `994EB25B735048856103FE9E064DA8CE6FA7ED8A687F356A5BB78DF7C1504D0A` |
| `Assets/Scripts/AI/Training/NormalRecoveryStorage.cs` | transaction/completion binding、after-set digest、復元障害注入点 | `4E6DDF8B706D210460DDB01C53115341B320615664D7574C0F22BCEC04067EFB` | `CA9D78BB6C3F3BA0B9538BE79AD4391234FD3E31D83F50E89F55AE87026C6BD8` |
| `Assets/Tests/EditMode/AI/NormalAdoptionDecisionTests.cs` | 承認α方式とChampion非リセット検証へ更新 | `C938D57DBAE7A65DA5B0BCD989640FE0C95CEDFBE191141A5C75F44DFC68F5E0` | `C3F9449DEBA9E257D5E72006378603C205CA7244BA71A6FE2BF1831E81742C0A` |
| `Assets/Tests/EditMode/AI/NormalRecoveryManagementTests.cs` | Completed αと通算番号二重使用拒否テスト | `2BB88672458084F3999FBE1F72EDF9567548CF9264A03959655C5D7157B42102` | `27B4AFC65D423789D176E9DE8825B24700C5C085FA823BF2A9D0CD9AD39A389A` |

### 10.2 新規ファイル

| ファイル | 役割 | SHA-256 |
|---|---|---|
| `NormalIntegratedLearningSettings.cs` | 承認設定、seed、探索、負荷暫定値、安全ゲート | `0EDA1A45F6705FA35331E50124B55B8F623095C586E9CBF3A990DB05727AB8C2` |
| `NormalIntegrationState.cs` | 権威状態、世代系譜、completion冪等性 | `6C83815B32416E5B8FBA8F14E9473E7C0E219926C7172255509BE4E752D68484` |
| `NormalEvaluationSuiteRegistry.cs` | 結果前割当、候補使い切りsuite台帳 | `14E76F7271966783A6EC6CBE42E36C8BE2633F8545C84EBCA8669F722A60B065` |
| `NormalStatisticalPowerAudit.cs` | 早期・20回監査、検出力警告、保証条件 | `6652A93279B82E03E635E8F094340E92FCA8350E2816DE0BCA635FBCC6A6C3E2` |
| `NormalIntegratedTransaction.cs` | 10役割一括更新、単調α台帳、ID結合 | `1A576EF1820E6D41EFA162E5C60F96E734991AB68CA2D3233E76CB18334AFAC3` |
| `NormalIntegratedLearningPipeline.cs` | 15工程の唯一のオーケストレーター | `761D4185F0FF436A6FA1EA18A48885B2E0BA822949EE74B1793C59D4F3C099FC` |
| `NormalIntegratedPreflight.cs` | PC-A読取り専用preflight | `69AC7AFB97016C50AD8D37BF547CDBE1A830A689B57D036B4FB2B17F9983D36A` |
| `NormalIntegratedLearningPipelineTests.cs` | 第5-F-2専用22テスト | `83A43EDF81F648B91B5C96CC7E49E62DCA5CB510D2D8F82576C8C605940D87C7` |

各新規`.cs`に対応する`.meta`も新規作成した。Unityテスト実行により`Goryujin.AI.csproj`と`Goryujin.AI.Tests.csproj`は自動再生成された。これらは生成物であり、保護基準対象外である。

## 11. テスト結果

| テスト | 結果 | 証跡 |
|---|---|---|
| 第5-F-2専用EditMode | 22/22成功、失敗0、スキップ0 | `TestResults/Stage5F2_20261127/stage5f2-dedicated-final2.xml`、SHA `06DA15ECF6FC81967C55433F741953FB27C41CACC33FF2EEDDCCA79783BB5018` |
| Unity EditMode全件 | 253/253成功、失敗0、スキップ0、275.732秒 | `TestResults/Stage5F2_20261127/editmode-all-final.xml`、SHA `F3418F3487126FEE03DCEF8756E3502774A0B9F94F93E13BE55317ABB1352F22` |
| Python全件 | 7/7成功、2.058秒、Python 3.13 | `TestResults/Stage5F2_20261127/python-tests.stderr.log`、SHA `1B63BE69251B1262DE11135D63A6F32DB89A3A9F29A003320BD67CA77983A7AC` |

確認した安全条件は次のとおりである。

- コンパイルエラー0。
- 旧評価・旧直接更新UI呼出0。
- 学習用・正式評価用profile混在0。
- 不完全ペア・中間結果採用0。
- α二重消費、二重採用、二重進捗確定0。
- 模擬復元失敗0。
- 実学習開始、実候補生成、正式評価、実モデル更新0。

## 12. 保護対象SHA-256照合

### 12.1 保護124件

- 欠落0。
- 承認済み変更2件: `IterativeLearningWindow.cs`、`NormalAdoptionDecision.cs`。
- それ以外の差分0。

### 12.2 拡張133件

- 欠落0。
- 承認済み変更5件: 上記2件、`NormalRecoveryProgress.cs`、`NormalRecoveryStorage.cs`、`NormalRecoveryManagementTests.cs`。
- それ以外の差分0。

`NormalAdoptionDecisionTests.cs`は既存ファイルだが133件基準外であり、承認α方式のテスト更新として個別SHAを第10.1節へ記録した。保護基準CSV及び既存監査記録は変更していない。

### 12.3 実成果物の不変確認

| 対象 | 最終SHA-256 | 結果 |
|---|---|---|
| Champion | `934584573B863B367D14BFA6231362CA77003630255A036139C668240005502E` | 変更なし |
| Checkpoint | 同上 | 変更なし |
| 実行用Normalモデル | 同上 | 変更なし |
| `iteration_state.json` | `1D34B11CC0F7BEA0401B7823A419DF332E9D0998BA3AFDEC6650706AC0E34579` | 変更なし |
| 予備20局面 | `98296A858C62BD0966E0E2152C30B5D12C52D50CB8BC0D25D35BDF20A14E02CD` | 変更なし |
| 確認100局面 | `03F84E5F0A6939C8A8CB5A6F4D3B8EF731E0E54FCB12A430B5794BAC5389923D` | 変更なし |

## 13. 未解決事項及び想定リスク

1. 実SelfPlayRunner、Python、正式ペア評価、実ファイルへ接続するoperationsは意図的に未実装・未有効である。第5-F-3でも実接続せず隔離adapterで総合検証する必要がある。
2. 31自己対戦・4正式評価、メモリー・ディスク閾値は未実測の暫定値である。
3. 検出力計算は設計用近似であり、実測A/B/C、ペア相関、符号交換可能性の監査が必要である。
4. 旧private実装はソース内に残る。正式入口から非到達だが、第5-F-4以前に削除するか保守用に残すかを再確認する必要がある。
5. 実PC電源断、NTFS書込み途中、ディスクフル、OS強制終了は未検証である。
6. α権威eventの長期保存、複製、破損時の手動復旧手順をF-3で確認する必要がある。
7. 統合状態の実保存形式と旧`iteration_state.json`移行は模擬payloadまでで、実ファイルを変更していない。

## 14. 第5-F-3で実施すべき検証

1. 隔離コピーで15工程を採用・不採用・予備不合格の各分岐まで通す。
2. 10役割の各置換位置、全検証後、Committed直前で停止する。
3. 各backup復元位置、全復元後、RolledBack直前で停止し、復元を複数回繰り返す。
4. transaction/completion/intent/after-set digestの各不一致、ID再利用、二重起動を注入する。
5. α予約・Interrupted再開・Completed・Abandoned・通算番号重複・モデルrollbackを検証する。
6. Champion≠Checkpoint正常系、世代飛越し、親SHA不一致、世代5超を検証する。
7. 不完全ペア、中間50組、異常局、profile混在から採用されないことを確認する。
8. 第1、5、10、20、40回監査、80％未満2回連続、最小p到達不能を模擬する。
9. 16/24/31自己対戦相当、1/2/4/8評価相当の短時間隔離負荷を測る。
10. メモリー20％警告・10％停止、ディスク式、長時間メモリー傾向を検証する。
11. 保護124件・拡張133件の承認外差分0、実モデル・進捗・suite差分0を再確認する。

## 15. 第5-F-3への移行可否

**明示承認を条件として移行可能**と判断する。

根拠は、統合入口、安全ゲート、承認済みα、早期監査、seed分離、Champion世代0、suite台帳、10役割transaction、completion結合、単調α台帳、冪等復元が実装され、専用・全件・Pythonテストがすべて成功したためである。

ただし第5-F-3は隔離模擬総合検証である。実学習、正式評価、実モデル、実Checkpoint、実`iteration_state.json`、正式suite使用状態への接続・更新は引き続き禁止する。第5-F-3を開始せず、次の承認を待つ。
