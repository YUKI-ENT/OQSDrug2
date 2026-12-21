# 薬歴統計・分析

職員ログイン後、下部ツールバーの職員メニューから「薬歴統計・分析」を開く。最初に表示される「薬効分類から検索・集計」は一般職員も利用可能。SQL直接入力、CSV出力、DB初期設定は管理者に限定する。

## 薬効分類から検索する

1. 「定型集計」で「抗菌薬・成分ランキング」などを選ぶか、「薬効分類」「小分類」「集計単位」を選ぶ。定型集計の選択時も年月、薬剤名、自院除外などの絞り込みは維持する。
2. 年月は開始・終了それぞれのチェックを入れて指定する。両方とも未指定なら対象年月不明を含む全期間。薬剤名・成分名、医療機関名・コードは部分一致、YJコードは前方一致。「自院除外」の初期値は既存の薬歴画面に合わせる。変更は分析画面内のみ。
3. 「検索・集計」または F5 で実行する。薬効分類別（3桁）で結果の行をダブルクリックすると、4桁分類、成分（YJ7）、製品へ順に絞り込める。名前付きの分類がない薬剤も、全薬剤からコードをたどって検索できる。
4. 構成比は絞り込み後の全明細に占める各行の割合。後発割合は先発・後発が判明した件数を分母とする。患者数は各行内の重複を除くため、行ごとの人数を合計しない。「単位別に数量を表示」で行を単位ごとに分け、単位不明の数量は表示しない。処方元別の集計では処方元コードの欠損を除外する。

[分類ファイル](../OQSDrug/Analytics/Resources/drug_categories.json) は実行ファイルの下の Analytics/Resources に配置する。編集後は分析画面を開き直す。定型集計が参照する Id は維持する。Prefixes はYJ前方一致のいずれか、Exclude は除外、Children は親条件を満たす明細からさらに絞り込む小分類。7桁指定も可能。分類の重なりで明細を複製しない。

分類は [厚生労働省の薬剤分類](https://shinryohoshu.mhlw.go.jp/shinryohoshu/yakuzaiMenu/doYakuzaiBunruiList) と [医薬品分類表](https://www.mhlw.go.jp/content/10808000/001699505.pdf#page=10) を参考にした暫定条件。抗菌薬は当初候補の61・624から616・617を除く。特定の効能、使用目的、投与経路は判定しない。施設の実マスタで対象薬剤を確認してから利用する。

## 初期設定と更新

管理者が画面を開くか「接続・権限確認」を押すと、分析用設定の状態を調べる。初回に「はい」を選ぶと、アプリに埋め込んだ [01_setup.sql](../OQSDrug/Analytics/Sql/01_setup.sql) を実行する。「いいえ」の場合は初期設定を行わず、同じボタンから再試行できる。通常起動時には実行しない。認証・監査には既存の職員セッションを使用する。

分析ロール、専用スキーマ、秘密値、VIEW、参照権限をトランザクション内で用意する。複数端末での更新は同じロックで直列化する。分析DBのバージョンは analytics スキーマのコメント「OQSDrug Analytics v1」で管理する。認識できる旧版の更新、VIEW欠落時の再作成、USAGE・SELECTの不足時の再付与は自動で行う。権限の取り消しだけでは分析機能の永続的な停止にはならない。アプリのログインに設定権限がない場合は、所有者による更新が必要。

同名オブジェクトの競合、未対応の版、仮名化用テーブルの欠損時には自動で上書きしない。旧手動版でスキーマにバージョンが付いていない場合も停止する。DB管理者が旧版の所有者・定義・権限・秘密値を確認し、互換性のある旧版に限りスキーマに「OQSDrug Analytics v0」とコメントしてから再試行する。秘密値は再作成しない。

**初回・設定済みのどちらでも、PUBLIC に TEMP がある場合は管理者に一度確認する。** 「はい」で現在接続しているDBの PUBLIC から TEMPORARY だけを解除し、実効権限を再検査する。個別の付与や別DBの権限は変更しない。PUBLIC に依存する他の一般ユーザー・連携ソフトが一時テーブルを使えなくなるので、必要な場合は先に個別付与する。「いいえ」の場合、設定済みのVIEWを維持し、実行を停止する。「接続・権限確認」で再試行できる。TEMP の直接付与や CREATE など別の過剰権限は自動変更しない。

## 導入前の確認と手動設定

1. 先に全更新端末を Phase 0.5 以降に更新する。古い端末は薬剤マスタを DROP するため、VIEW 作成後に更新エラーになる。
2. バックアップと復旧手順を確認し、まずテストDBで検証する。対象は PostgreSQL 16 以上。アプリはログイン時と同じ接続先・資格情報・CA設定を別接続に使う。院内ネットワークでは [TLS 設定](postgresql-tls.md) も確認する。
3. 管理者が対象DBを確認し、[00_check_environment.sql](../OQSDrug/Analytics/Sql/00_check_environment.sql) を実行する。対象列の不足、同名ロール・スキーマ、TEMP・CREATE・関数の実効権限を確認する。ロールはクラスタ全体で共有される。
4. 移行期間は既存の postgres スーパーユーザーで接続できる。例外はこの名前のスーパーユーザーに限定する。分析用の別接続で SET LOCAL ROLE oqs_analytics を行い、読み取り専用と実効権限の検査に合格した場合だけ入力SQLを実行する。将来はスーパーユーザー、ロール作成、DB作成、レプリケーション、BYPASSRLS を持たない一般ログインに移行する。既存処理には認証テーブルの初期化や別のマスタの再作成がある。既存の postgres 自体の権限を変更しない。
5. 手動で導入する場合だけ、管理者が内容を確認して [01_setup.sql](../OQSDrug/Analytics/Sql/01_setup.sql) を対象DBに適用する。信頼できる管理者がスキーマ、仮名化用の秘密値、VIEW を所有する。アプリ用ログインにその所有権や秘密値の参照権限を与えない。秘密値の再作成で患者キーが変わるため、バックアップと復旧範囲に注意する。
6. スクリプト末尾のコメントは管理者向けの例。postgres スーパーユーザーにはロールの付与は不要。一般ログインに移行する際はそのログインに oqs_analytics を INHERIT FALSE、SET TRUE、管理権限なしで直接付与する。どちらの接続でも分析ロールに PUBLIC 経由の TEMP や CREATE が残る場合は実行を拒否する。これらの権限変更は他の利用者にも影響する。必要な職員用・連携用ロールに権限を個別付与して影響を検証してから変更する。ユーザー定義関数や拡張の EXECUTE も同様に確認する。アプリが既存DBの共通権限から自動で解除するのは、確認済みの TEMP に限る。
7. アプリ用ログインで以下のトランザクション内に [02_verify.sql](../OQSDrug/Analytics/Sql/02_verify.sql) の SELECT を挿入して検査する。空文字が合格。画面からも毎回同じ検査を行う。

```sql
BEGIN READ ONLY;
SET LOCAL ROLE oqs_analytics;
SET LOCAL search_path = pg_catalog;
-- ここで 02_verify.sql の SELECT を実行
ROLLBACK;
```

単一ログインは運用上の選択。postgres の資格情報を直接利用できる人は、分析画面の外でスーパーユーザー権限を行使できる。アプリの制限だけではDBへの直接アクセスを防止できない。端末・接続元・認証情報を管理し、運用前に管理者がロール所属、PUBLIC、拡張機能、危険な関数、所有権を点検する。実行時検査だけで全権限の安全性を証明することはできない。

## 入力と結果の扱い

SQLは限定した文法で解析して組み直す。参照元は analytics.v_drug_analytics と先行する読み取り専用CTEだけ。単一のSELECT、WHERE、GROUP BY、HAVING、ORDER BY、LIMIT、集計・ウィンドウ関数の一部を扱う。別名には AS を指定する。JOIN、再帰、任意の関数、型キャスト、コメント、複数文は未対応。文字列は単一引用符で囲み、内部の引用符は二重にする。バックスラッシュは使用しない。

自院を除いた処方元別・単位別の集計例

```sql
SELECT institution_code, institution_name, unit,
       count(*) AS records, count(DISTINCT patient_key) AS patients,
       sum(total_quantity) AS quantity
FROM analytics.v_drug_analytics
WHERE prisorg <> 1 AND institution_code IS NOT NULL AND unit IS NOT NULL
  AND record_month BETWEEN '202504' AND '202603'
GROUP BY institution_code, institution_name, unit
ORDER BY records DESC
```

- revised が TRUE の明細を除く。患者数は ptidmain を仮名化したキーの重複を除く。キーは個人情報として扱う。NULL は患者数に含まれない。
- record_month は収録元の対象年月。形式不正は NULL。年度は4月開始。収録患者や収録期間の差、直近月の遅れに注意する。
- 機関コード3文字目が4なら処方元に prlshcd と prlshnm を使う。自院除外は既存画面に合わせて prisorg <> 1 とし、NULL も除外する。
- total_quantity は1日量×日数。単位を混ぜず、必要に応じて製品・規格を分ける。薬歴明細数は処方箋枚数ではない。服用実績や地域全体の処方を示さない。
- YJ未登録明細も残す。YJ7 は一般名と一対一とは限らない。
- 最大10,000行、64列、結果値の概算16 MiB。上限到達時は表示された範囲のみCSVに出力する。CSVはUTF-8 BOM付き。表計算ソフトでの数式解釈を避けるため該当する文字列の先頭に引用符を付ける。クリップボードの値は未加工なので貼り付け先に注意する。
- 実行は最大30秒、ロック待機3秒。DB接続、監査、画面表示の時間は別途かかる。監査テーブルに職員、日時、操作、SQLのSHA-256、所要時間、取得件数、成否を記録する。結果・SQL原文は記録しない。DBサーバー側のログ設定も別途確認する。

## 検証

x86 Debug ビルド後、PowerShell で次を実行する。PostgreSQL 16以上の initdb と pg_ctl を含むディレクトリを指定する。テストはループバック上の一時クラスタを使い、既存のDB設定は使用しない。

```powershell
./tests/Run-AnalyticsTests.ps1 -PgBin 'C:\Program Files\PostgreSQL\17\bin'
```

PostgreSQL 公式資料 [ロールの所属](https://www.postgresql.org/docs/current/role-membership.html)・[権限](https://www.postgresql.org/docs/current/ddl-priv.html)・[VIEW](https://www.postgresql.org/docs/current/sql-createview.html)
