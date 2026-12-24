# 五竜陣AI共通化 第2段階　HARD採用モデルと本番モデルの同一性

2026年12月24日　5ryujin-4 / main

調査基準 [2a0037af72588ed6774f49a39a461956ad9fc2b9](https://github.com/pentragon1416-web/5ryujin-4/tree/2a0037af72588ed6774f49a39a461956ad9fc2b9)

## 1. 判定

**実装と限定検証は合格。正式HARDの本番収録・配布は未実施。** この作業先には実物の TrainingArtifacts/Hard がない。既存の同梱JSONから正式HARDの期待値を作らなかった。現状のままではHARD対戦は始まらない。EasyとNormalは従来のまま使用できる。

## 2. 変更前の実装と呼び出し順

行番号は基準コミット。表中の Editor は `Assets/Editor/AI/`、AI は `Assets/Scripts/AI/`、Scripts は `Assets/Scripts/` を指す。

| 対象 | 実装 |
|---|---|
| HARD候補生成 | Editor/HumanLearningWindow.cs 32–75 のボタン → 78–150 の RunTraining。HardTrainingPaths と HumanTrainingDataSelector を使い、Runs 配下に候補、現行バックアップ、評価棋譜、レポートのパスを用意。151–225 で Current を再開元に指定し Python を起動。Training/train.py 449、524–555 → 294–345 の train、402–446 の save_model → 387–399 の一時書込みと置換。今回この入口は実行していない。 |
| HARD採用評価 | HumanLearningWindow.cs 150、227–251、325–333 → AI/Training/ModelEvaluationRunner.cs 21–59、75–88 → AI/Training/SelfPlayRunner.cs 176–221。先後交替、seedは開始値＋局番号。AI/Agents/HardSearchAgentFactory.cs 8–40 が両席を生成。ModelEvaluationRunner.cs 126–193 が勝敗を集計。HumanLearningWindow.cs 18–19、242–283 が40局・先後各20局・全局正常・勝率55%以上の判定と記録を担当。 |
| 正式採用、Current、履歴 | HumanLearningWindow.cs 285–293 → AI/Training/HardTrainingSupport.cs 内の HardModelRepository.TryAdopt 475–486 → Adopt 488–572。HardTrainingPaths 368–416 が Hard/Current/human_policy_model.json、Adopted、Runs を定義。463–473 で Current と ID別履歴を照合。574–670 はSHA計算、履歴保存、復旧、検査。 |
| 本番開始 | Scripts/GameLauncher.cs 219–224 → 141–177 の InitializeCpuMatch → Scripts/CpuMatchController.cs 33–69 → 227–246 の CreateAgent → 248–268 の LoadModel。Editor再生とPlayerは同じ Resources.Load&lt;TextAsset&gt; を使用。AI/Agents/HardSearchAgentFactory.cs 8、14–19、28–39 → AI/Agents/MctsAgent.cs 108–184、314、411 → AI/Agents/PolicyValueModel.cs 78–117。 |
| 既存収録 | Assets/Resources/AI/policy_value_model.json の1行目にIDと各形式の版。Editor/IterativeLearningWindow.cs 24、375–384 に旧反復学習のコピー・再取込み処理があり、109–116 の開始UIは無効。HARD採用からの同期はない。AI/Training/NormalIntegratedPreflight.cs 52–69 にもこのファイルを使う比較がある。 |
| 検査・エラー | PolicyValueModel.cs 34–76、151–184、215–302 はJSON、版、特徴量数、ネットワーク寸法、有限数を検査。122–149 が埋込み推論照合。旧本番は text を Read するだけで、欠落・例外で null を返して深さ10のモデルなし探索に移行。CpuMatchController.cs 158–168 は思考例外でPASS。 |
| 正当なモデルなし測定 | Editor/CpuStrengthEvaluationMenu.cs 72 → AI/Evaluation/CpuStrengthEvaluator.cs 22–30、43–44、58–61。旧同梱モデルを使う強さ測定とモデルなし側を維持。正式なHARD対戦とは別用途。 |

## 3. 問題点

評価と採用の間で同じIDの別内容に交換できた。採用時に初めて候補のSHAを計算しており、評価済みバイト列との照合がなかった。集計だけでも採用に進めた。旧レポートは更新前に採用可と記録していた。本番の同梱モデルと採用履歴は独立しており、本番では埋込み推論検査も実行していなかった。別環境の記録やテスト内の固定IDは正式な証拠としていない。

## 4. 採用と復旧

以下は変更後の行番号。

1. PolicyValueModel.cs 48–76 で、読んだバイト列からSHA・サイズを求め、同じデータで構文・版・特徴量・推論を検査する。HumanLearningWindow.cs 150、227–239 と ModelEvaluationRunner.cs 21–38、128–149 が、実際に使用した両モデルと設定を評価結果に保持する。単なる FromSeries では採用できない。
2. HardModelManifest.cs 22–47 で正式条件と先後・乱数順を確認。HardTrainingSupport.cs 495–519 で採用処理を排他制御し、再読込した候補と現行の両方を評価時と照合する。評価なしの公開 Adopt は廃止した。評価合格と更新完了を HumanLearningWindow.cs 253–300 の evaluationAccepted と accepted に分ける。レポートは採用の信頼元には使わない。
3. HardTrainingSupport.cs 520–604 で上書き禁止の履歴と管理情報を作成。Current を退避付きで置換し、再読込、推論、旧・新履歴、候補、Current、記録を検査。最後に Current/adoption.sha256 を同じディレクトリ内で移動または置換して確定する。前の確定値は .previous-* に残る。記録や確定値の一方しかない状態や不一致は拒否する。
4. 通常の失敗時は 629–649 の RestoreCurrent で旧本体を戻す。復元自体に失敗した場合は退避と履歴を残す。強制終了時は更新を止め、退避・両履歴・確定値を別に保全する。最後の確定値に一致する履歴の記録と本体を確認し、対応する旧本体を Current に復旧して RequireCurrentManifest で再検査する。旧形式へ戻す場合は旧履歴との一致まで確認し、本番収録には使わない。確定値が不明なときは再生成せず保留する。停電・媒体障害からの自動復旧は未検証。

## 5. 管理情報

`Adopted/<ID>.json.manifest` は UTF-8、BOMなし、LF区切り、順序固定の `hard-v1`。HardModelManifest.cs 49–123 が全項目を再構成し、完全一致と記録全体のSHA-256を確認する。

| 内容 | 項目 |
|---|---|
| モデル | modelId、sha256、size（バイト）、previousId、previousSha256、adoptedUtc（UTC） |
| 互換性 | format=json-v1、modelVersion、rulesVersion、stateVersion、actionVersion、stateFeatureCount、moveFeatureCount。GameCore/GameState.cs 14 と AI/Training/PolicyValueFeatureEncoder.cs 14–19 の定数を使用 |
| 評価 | games=40、first=20、second=20、minimumWinRate=0.55、firstSeed、workers、wins、losses、failures=0、accepted=true。勝率は wins / games |
| 探索 | search。HardSearchAgentFactory.cs 9–15、31–42。hard-c-v1、256回、最大24手、深さ0、任意PASS可、序盤抽選なし、到達・干渉あり、探索定数のビット表現 |

旧形式は Current と Adopted の一致と埋込み検査を通れば比較相手にできる。日時・評価条件・成績などは未確認。旧記録を自動変換しない。SHAは照合のために使用し、信頼元の正当性は正式記録とビルド環境の管理を前提とする。署名による配布元認証やアプリ全体の旧版への差し戻し検出は対象外。

## 6. 収録と実行

- HardModelBuildCheck.cs 17–52 の明示操作で正式記録を取り出し、専用の `Assets/Resources/AI/hard_adopted.bytes` とUnity取込み後のバイト列を照合。記録本文をBase64で表したものと記録のSHAを、Git対象外の HardModelRelease.Generated.cs に固定する。モデルの自動コピーは行わない。54行以降のビルド直前検査で再度 Current、履歴、組込み記録、収録ファイル、取込みデータを確認。片方欠落や不一致なら中止。両方未収録の構成は警告し、HARDなしでの利用を許容する。
- CpuMatchController.cs 34–80、243–264 → HardModelRelease.cs 13–38 → HardModelManifest.cs 119–123 → PolicyValueModel.cs 53–75。本番はEditor・Playerともに組込み記録のID、サイズ、SHAと Resources の生バイトを照合。専用コピーを検査・解析してそのインスタンスを渡す。埋込み検査の許容差は 1e-9。実行中に TrainingArtifacts は不要。採用後に未更新の既存アプリは配布時点の記録のまま動く。
- 異常時は CpuMatchController.cs 159–185、266–280 で時計と操作を止め、着手・PASSを拒否する。MainScene.unity 433–448、1098–1118、2884 の既存表示を使用。英語の短い停止案内とHOMEへの誘導を表示し、例外の詳細をログに残す。EasyとNormalの生成、モデルなし測定、共通探索ループには変更なし。

## 7. 変更・追加ファイル

| 区分 | ファイル |
|---|---|
| 変更 | `.gitignore`、`Assets/Editor/AI/HumanLearningWindow.cs`、`Assets/Scripts/CpuMatchController.cs` |
| 変更 | `Assets/Scripts/AI/Agents/HardSearchAgentFactory.cs`、`Assets/Scripts/AI/Agents/PolicyValueModel.cs` |
| 変更 | `Assets/Scripts/AI/Training/HardTrainingSupport.cs`、`Assets/Scripts/AI/Training/ModelEvaluationRunner.cs` |
| 変更 | `Assets/Tests/EditMode/AI/HardTrainingStage3Tests.cs`、`Assets/Tests/EditMode/AI/SelfPlayTests.cs`（合成モデル作成関数をテスト内で共有） |
| 追加 | `Assets/Editor/AI/HardModelBuildCheck.cs`、`Assets/Scripts/AI/Agents/HardModelRelease.cs`、`Assets/Scripts/AI/Training/HardModelManifest.cs` と各 .meta |
| 追加 | `Docs/HardModelIdentity_20261224.md` |

## 8. 限定検証

第1段階の .NET Framework 4.8 x64 Release、Unity 2022.3.62f3 付属参照・NUnitと同じ方式で、対象メソッドを隔離プログラムから実行。第1段階の Program.cs の81件と Control.source の追加4件を合わせた。今回の記録は Git対象外の TestResults/HardIdentity2a0037a に分離した。

| 試験 | 合格 |
|---|---:|
| CpuStrengthEvaluationTests / SelfPlayTests | 6 / 19 |
| ContinuationCandidateRegressionTests / PreparedGoalDefenseRegressionTests / SafeTouchdownChoiceRegressionTests | 8 / 6 / 6 |
| TdSafetyRegressionTests / TrainingMctsAgentCompatibilityTests / ArrivalEvaluationTests / HardTrainingStage3Tests の境界条件 | 14 / 5 / 20 / 1 |
| 以上の第1段階回帰 | **85 / 85** |
| 合成モデルによる既存リポジトリ試験（領域外、採用、却下、復旧） | 4 / 4 |
| 追加試験（正常なID・SHA・推論・全着手統計、異常な収録6、異常な形式・特徴量・推論10、管理記録と独立したID検査1、評価後変更と未結合3、不完全な確定4、2世代の保全と途中失敗1） | 26 / 26 |
| 重複なし合計 | **115 / 115** |

欠落、切断、旧モデル、1バイト変更、別ID、同じIDで内容違いを拒否。テスト用の異常な形式等は合成した記録と組み合わせ、SHAが通った後の検査も実施。合成40局結果は実対局の成績ではない。実モデルは読取りのみ。初期局面の価値と351手の方策で旧読込みと検査付き読込みの推論結果が一致した。

別枠で Unity の画面・資産APIを模擬し、実際の収録処理、生成コードの再コンパイル、ビルド前検査、CpuMatchController を通した。未収録、片側欠落、正常、破損、思考例外を確認。異常時はCPUのPASS追加なし、時計と入力停止、HOME案内あり。Easy・NormalでHARD資産の読込み0回。

Editor関連と限定試験のコンパイルは警告・エラーとも0。古い外部 Assembly-CSharp の参照だけでは CpuDifficulty が存在しなかったため、現行の Assets/Scripts 全体と対象EditorコードをUnity参照でコンパイルした。エラー0、変更対象外の警告60件（CS0649が58、CS0169とCS1717が各1）。

## 9. 性能と安全基準

既存同梱JSONの読取り専用測定。各1回の慣らし後12回。旧方式はデコード済み文字列の解析、検査付きはメモリ上のバイト列の複製・SHA・デコード・解析・埋込み推論まで。平均3.097 → 5.371 ms、中央値2.701 → 5.520 ms、平均累積割当2,396,415 → 4,124,446バイト。実物の正式記録やUnityの資産取得は含まない。別に小さな合成モデルの組込み記録検査からエージェント生成までは平均0.146 ms。割当は途中で解放される領域を含む。毎手のSHA照合はなく、探索時間・実機常駐量の差は未計測。

開始前12標本（14時59分34秒～49秒）で物理余裕44.11～45.03%、OSコミット43.54～43.93%、Pages Output/sec 全件0、D空き796.06 GiB、競合0。第1段階の報告とNormal再検証報告286–296行も参照。検証開始時ごとに再確認し、試験プログラム内では約300 msごとにも物理余裕40%未満またはコミット75%以上で終了する設定を使用。80%前の予防停止を兼ねる。安全停止なし。

## 10–11. 保全と未確認事項

既存同梱JSONの作業前後SHA-256は `960D03654A6B548CC8952D45D33E7E0317BB0AAE7605522D8C5249350215D7DF` のまま。IDは `policy-value-20261123_095119_171`。実学習、再学習、実採用、実Current更新、実棋譜・既存検証成果の変更、ルール・探索能力の変更、5ryujin-5への反映、WebGLビルド・公開は行っていない。Unity Editorの再生・実際の取込みとビルドコールバック、Player・WebGLでのSHA・数値精度、表示、応答時間は未確認。

## 12. 後日の5ryujin-5への反映手順（未実施）

1. 別途承認後、反映先の差分、共通探索、ルール・特徴量、非公開設定を確認し、対応するコード・テスト・除外設定を移す。履歴や学習ファイルをGitに追加しない。
2. 収録許可と正式な記録を確認。ビルド用の隔離環境で Current・Adopted・確定値を照合する。旧記録だけなら未確認のまま止める。モデル内にローカルパス等が含まれ得るため、配布可否も先に確認する。
3. 許可済みの同一バイト列を専用 .bytes に配置する。Unityの「Tools → 五竜陣 → HARD収録モデルを照合して採用記録を組み込む」でIDとSHAを確認し、再コンパイルする。自動でモデル本体を変換しない。
4. 収録済みであることを確認して回帰と異常系検査を再実行。Editorの画面とPlayerで正常・異常動作を確認し、別途許可された段階でWebGL実機検証・公開判定を行う。

## 13–14. Gitと残課題

開始時はローカル main、origin/main、GitHubのmainが基準コミットで一致し、未コミット変更なし。実装コミットは `git log -1 --diff-filter=A --format=%H -- Docs/HardModelIdentity_20261224.md` で特定可能。通常プッシュ後のリモート照合結果は完了報告に記載する。正式HARDの選定・配布権限・収録とUnity実機確認は別工程。
