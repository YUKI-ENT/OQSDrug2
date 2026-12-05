# OQSDrug2 ： オンライン資格確認 xml薬剤情報取得表示ソフト <<薬剤情報、AI機能(ollama)強化版>>

## 概要

[OQSDrug version1](https://github.com/YUKI-ENT/OQSDrug)の後継バージョンです。
主な変更点としては、
- バックエンドデータベースをAccess mdb形式からPostgreSQLに変更
- 薬剤添付文書情報を持たせており、薬剤相互作用情報（併用禁忌や注意）のリスト形式表示が可能
- **AI機能**：ローカルLLMである`ollama`が使える環境では、xml薬歴取得後、**自動で投薬内容から疾患状況を推論して表示**可能
- 薬剤添付文書も本ツールからインターネット接続無しで表示可能
- 添付文書情報もPostgreSQLに構造化した状態（JSON形式）で保存してありますので、今後LLMの学習等に利用加工が可能
  
となっております。

|   環境      | PostgreSQLなし      | PostgreSQLありOllamaなし | PostgreSQLあり、Ollamaあり                 |
|---------------|---------------------|-----------------------|-----------------------------|
| xml薬歴健診歴表示  | △(動作保証外)   | ⭕️                    | ⭕️                      |
| 薬剤添付文書表示 | ❌️                |  ⭕️                  |  ⭕️                     |
| 相互作用表示    | ❌️                |  ⭕️                  |  ⭕️                     |
| AI要約表示     | ❌️                |  ❌️                  |  ⭕️                     |



逆にVersion1からは、**PDF形式でのファイリング機能は削除しました**。引き続きPDF形式で薬歴を見たい方は、RSBaseやOQSDrug version1系統を利用するようにお願いします。

<<**紹介動画**>>

[![OQSDrug2紹介動画](https://img.youtube.com/vi/fN649h3mmT0/hqdefault.jpg)](https://youtu.be/fN649h3mmT0)


<<相互作用表示画面>> **投与中の薬剤すべての相互作用薬**を一覧表示し、相互作用相手薬剤ダブルクリックで、その添付文書を開けます。
![スクリーンショット 2025-11-25 234411](https://github.com/user-attachments/assets/a1bcc6d3-1914-4806-ae53-895b4d817eb0)

<<AI推論表示画面>>
- ローカルLLM(ollama)を使いますので、個人情報がインターネットにでることはありません。
- プロンプト内容は自由に編集できます。こちらは投薬内容から疾患を推測させています。
![DI3](https://github.com/user-attachments/assets/a66d916c-3d1b-4d73-943d-30db991f9952)

 <<添付文書表示画面>>
 - PMDAから取得したSGML(XML)ファイルをタブ形式で表示しています。**文書内検索、薬剤相互作用のリスト表示、ダイナミクスKorodataに含まれる禁忌リスト**も表示可能です。
 - 事前に設定した「眼圧 OR 緑内障」や「QT OR Torsade」等のキーワードを自動で検索し、ヒットした項目だけ表示します。
   <img width="957" height="974" alt="スクリーンショット 2026-08-28 104718" src="https://github.com/user-attachments/assets/46dac9a0-26fb-4b94-872e-6df702d1143b" />

 <<相互作用自動チェック機能（COM連携時のみ）>>
 - ダイナミクスと**COM連携**してる場合、ダイナミクスで処方を入力して `外来加算` ボタンを押したタイミングで他院の処方薬剤と相互作用チェックを行い、問題があるときはポップアップメッセージを表示します。
 - 相互作用チェックは、
     1. ダイナ入力薬の併用禁忌、併用注意薬にマイナ薬歴薬剤名、一般名が含まれるか
     2. マイナ薬歴薬剤の併用禁忌、併用注意薬にダイナ処方薬名、一般名が含まれるか
     3. 厚労省の禁忌データに一致するか

   をチェックします。

   ただし、**「マクロライド系抗菌薬」とか「CYP3A阻害薬」等の薬剤グループのチェックにはヒットしないので、該当無しでも安全性を保証するものではないことをご了承ください。**
   
   <img width="362" height="154" alt="スクリーンショット 2026-09-26 182755" src="https://github.com/user-attachments/assets/8f1ee914-b828-403a-8898-ed7645611509" />

   <img width="708" height="532" alt="スクリーンショット 2026-09-26 182929" src="https://github.com/user-attachments/assets/5adb1169-38ff-4865-95f3-c314682e37dd" />
  

        
---

## 動作条件
- **PostgreSQL**
  - ある程度は従来のAccess mdb形式(OQSDrug_data.mdb)でも動作しますが、**薬剤併用情報やAI機能はPostgreSQL使用時しか動作しない**ようにしてあります。
  - PostgreSQLのバージョンは**15以上**が推奨です。RSBaseのPostgreSQLサーバーにデータを置くこともできるかもしれませんが、バージョンが古いPostgreSQLですとJSONB形式の保存や検索ができない可能性があるので、できれば別サーバーで新しいバージョンのものを入れてください。
      
- **Ollama、LMStudio等 LLMサーバー**
  - OllamaやLMStudio等LocalLLMやOpenAI互換APIが利用できる環境では、**病名病態等の推論機能**が利用できます
  - 病名の推論では、`gemma3:12b`、`gpt-oss:20b` あたりが安定した出力でした。これらのモデルを動かすには、16GB以上のVRAMを積んだNvidia製GPUが必要です。当方では、**CPU Intel Corei9-9900、メモリ32GB、GeForce RTX5080 16GB/ Ubuntu24.04の環境**で安定動作を確認しました。
  - OllamaはWindows、Macでも動作するようですので、[ダウンロードサイト](https://ollama.com/download/windows) からインストールしてください。
  - OllamaやLMStudioもLAN内のPCからアクセスできるよう設定が必要です。
    
- **ダイナミクス**  
  ダイナミクスが本ソフトの必須環境です。

  - ダイナクライアントとCOM連携する方法
  - 従来の取込専用PCを用意してdatadyna.mdb とリンクして使用する方法

  があります。 詳しくは [設置方法](https://github.com/YUKI-ENT/OQSDrug2/blob/main/README.md#%E8%A8%AD%E7%BD%AE%E6%96%B9%E6%B3%95) を参照してください。 
  
- **RSBase**  
  RSBaseがあればRSBaseの薬剤情報詳細も表示できます。またRSBase側で、xmlの薬歴や健診歴を表示できます（設定要）。

### 実行環境
- .NET 4.8Frameworkが必要です。最近のWindows10以上ではデフォルトでインストールされていますが、起動できない場合、以下のリンクから **.NET Framework 4.8 ランタイム** をダウンロードしてください：  
[公式ダウンロードページ](https://dotnet.microsoft.com/ja-jp/download/dotnet-framework/net48)
 
- **Accessデータベースエンジン**  
  実行PCにAccessデータベースエンジンが必要です。
  - **Access 32bit版** のインストール
  - または **Access ランタイム 32bit版** のインストール
   ( [公式ダウンロードページ](https://www.microsoft.com/ja-jp/download/details.aspx?id=50040) )
    で導入されます。
    ※ 2025年10月以降 サポート終了となり上記がリンク切れですので、[転載しておきます。](https://github.com/YUKI-ENT/OQSDrug2/releases/tag/Access_runtime)

---

## 設置方法

設置方法は大きくわけて2パターンあります。以前はパターン2の方法を推奨していましたが、Ver2.26.9.26 以降では、パターン1のCOM連携方式を推奨します。

パターン1のCOM連携では、ダイナミクスで入力した薬剤とマイナ薬歴の他院薬剤との相互作用チェックを自動で行うことが可能ですが、ダイナクライアントが開いているときしか、取込を行うことができません。

|               | 1. ダイナクライアントとCOM連携      | 2. 従来の取込専用PC設置     |
|---------------|---------------------|-----------------------|
| 取込を行うOQSDrug | ダイナクライアントを開いているPC   |  取込専用PC   |
| PostgreSQLの設置場所 | どこでも可だが診察室PC推奨 | どこでも可 |
| 相互作用チェック | ⭕️               |    ❌️                 |
| 動作の安定性    |   ダイナが少し重くなる可能性あり   |  ⭕️       |


1. [パターン1] **診察室等、ダイナクライアントを動作させているPCでOQSDrugをインストールし、COM連携する**

   <img width="627" height="627" alt="OQSDrug_network" src="https://github.com/user-attachments/assets/bc5016c9-449e-4eed-aaf1-0136712487b0" />

   診察室等ダイナクライアントが動いているPCにOQSDrugをインストールし、ダイナクライアントとCOM連携で資格情報を読み取ります。この場合、**ダイナクライアントの「患者マスター」を開いている場合のみ取込を行います。**

   PostgreSQLはダイナLAN内のどこに配置してもOKですが、診察室PCを推奨します。

  
2. [パターン2]   [Version1のとき](https://github.com/YUKI-ENT/OQSDrug?tab=readme-ov-file#%E9%81%8B%E7%94%A8%E6%96%B9%E6%B3%95)と同じく、**取り込みを行うOQSDrugは、**
     - **ダイナミクスが動いていないPCに設置して、ダイナサーバーのdatadynaにリンク**
 
   して使用してください。
   PostgreSQLサーバーはダイナLANのどこにおいても結構です。
   <img width="512" height="512" alt="Gemini_Generated_Image25" src="https://github.com/user-attachments/assets/1d0e5119-5cf7-4326-8211-567215ac210e" />




## インストール方法

1.**PostgreSQLのインストール**

  [PostgreSQLダウンロードサイト](https://www.postgresql.jp/download) からサーバーOSにあったものをダウンロードしてインストールしてください。
  - PostgresSQLのデータ置き場はできればDドライブ等にしたほうが管理がしやすいです。
    ![スクリーンショット 2025-11-25 223058](https://github.com/user-attachments/assets/53f5fb74-69a2-4118-b9bb-95224294d803)
  - 管理者(postgres)パスワードの設定で設定したパスワードでOQSDrugからアクセスします。
    ![スクリーンショット 2025-11-25 223306](https://github.com/user-attachments/assets/35395bef-af72-4efd-87b6-04f82f7370e3)
  - あとの設定はデフォルトで動くと思います。
  - 外部からアクセス可能にする設定：`pg_hba.conf` **の追記、Windowsファイヤーウォールのポート5432の開放**は必要です。
    - PostgresSQLのデータ置き場のフォルダに、`pg_hba.conf`というファイルがあるので、これをメモ帳等で最終行に以下を追記します。(ネットワーク状況に応じてアドレスは変更してください)
      ```
      host    all             all             192.168.11.1/24         scram-sha-256
      ```

    - PostgreSQLサービスを再起動します
    
      ![スクリーンショット 2025-11-25 225643](https://github.com/user-attachments/assets/13d02afe-97b6-4108-b0dc-bb1a47b29744)

    - それでも繋がらない場合は、Windowsファイヤーウォールの設定も確認します。普通は自動で許可されているはずです。
    
      ![スクリーンショット 2025-11-25 225912](https://github.com/user-attachments/assets/fa68f8fe-8cba-4deb-bbe4-76abfcfbb8df)


2. **OQSDrugのインストール**

    [Release一覧](https://github.com/YUKI-ENT/OQSDrug2/releases)から**OQSDrug2_v2.xx.xx.xx.exe(インストーラになってます) をダウンロード**
   
    これを実行するとインストールが始まります。
   
3. <<**初回または薬剤情報バージョンアップ時のみ**>> 薬剤添付文書データ：`DrugSGMLdata_xxxxxxxx.backup` を[こちら](https://github.com/YUKI-ENT/SGML2SQL/releases)からダウンロードしてインポート作業を行ってください。
   
---

## 運用方法
運用方法は、[Version1のとき](https://github.com/YUKI-ENT/OQSDrug?tab=readme-ov-file#%E9%81%8B%E7%94%A8%E6%96%B9%E6%B3%95)と同じく設置してください。


## 設定と動作の説明

PostgreSQLの設定と相互作用、AI機能以外の基本機能は[Version1](https://github.com/YUKI-ENT/OQSDrug?tab=readme-ov-file#%E8%A8%AD%E5%AE%9A%E3%81%A8%E5%8B%95%E4%BD%9C%E3%81%AE%E8%AA%AC%E6%98%8E)と同じですので、新機能の部分のみ説明します。

- **初期設定**
     ![top2](https://github.com/user-attachments/assets/35b5e62e-cfa8-4851-8dac-891a1cff562c)
     - 右上の「`設定`」を開きます
     - `設定`は`共通設定`、`取込設定`、`Viewer設定`、`Bulk Tool設定`に分かれています。
     - 取込機能を使うときは、`共通設定`、`取込設定`が必須で、Viewerとして使うときは、`共通設定`、`Viewer設定`が必須です。
     - **共通設定**
       
       <img width="617" height="553" alt="setting1" src="https://github.com/user-attachments/assets/6a8d9bd3-5ab4-4b18-a794-5ea84840f6af" />
 
       - OQSDrug2ではデータベース形式mdbでも一部動作は可能ですが、薬剤添付文書機能や相互作用検索、AI機能、BulkTool機能はPostgreSQLにしか対応していないので、PostgreSQLを使うことをおすすめすます。 
       - OQSDrug version1の設定ファイルも読み込めますので、まずversion1で設定の`エクスポート`をしてから、そのconfigファイルをインポートすると、医療機関コード等の設定がそのまま移行できます。
       - `データベース形式`で、`PostgreSQL`を選択後、 `サーバーアドレス`、`Port`(デフォルト5432推奨)、`ユーザー名`(デフォルトpostgres推奨)、`パスワード`(PostgreSQLインストール時に設定してください) を設定
       - 「象のマークのついた`設定`」ボタンを押す
    
       - PostgreSQLの設定画面になります。左上の部分が接続状況を示します。初期状態では以下のようになるはずです。

         ![PG11](https://github.com/user-attachments/assets/b226eac0-df0f-4319-9767-aba804834dcf)

       - 「`データベース/テーブル新規作成`」ボタンを押します。
       - 成功すると以下のように、`OQSDrug_data:Ready`が点灯します。
 
         ![PG12](https://github.com/user-attachments/assets/57a35355-d605-479c-b745-b7d419322b15)

       - 従来の `OQSDrugdata.mdb` を引き継ぐ時は、`移行元mdb`を選択後、`データ移行開始` ボタンを押してください。数分かかることもありますが、成功すると以下のようになります。引き継がずに新規に使用する場合はこのステップは不要です。
 
         ![PG13](https://github.com/user-attachments/assets/ca058531-fa53-4306-b2fb-d4e8ea2dff50)

       - **薬剤情報データベースをインポートします** [Release一覧](https://github.com/YUKI-ENT/SGML2SQL/releases/) から`DrugSGMLdatayyyymmdd.backup`(約200MBあります)をダウンロード後、`Backupデータのインポート`ボタンを押して、このファイルを選択してください。インポートには1-5分程度かかります。インポート中は以下のような表示になり、フリーズしたみたいに見えますが、完了するまで操作しないようお願いします。

         ![PG14](https://github.com/user-attachments/assets/5a3096d1-61ec-460a-b180-0945279a154c)

       - 完了すると以下のようになります。これで初期設定は完了です。Version1と同じように操作できます。

        ![PG15](https://github.com/user-attachments/assets/43d4fbec-60fe-45ae-8687-3df66592fbfb)

       - **バックアップ機能** `保存先`のフォルダを選択後、 `バックアップ`ボタンを押すと、薬歴、健診歴、取得歴ログなどのテーブルを外部ファイルに手動保存します。 `自動`にチェックをいれると、3時間毎に自動で指定フォルダにバックアップ作成します。7日経過すると削除される設定です。
     
       ![PG16](https://github.com/user-attachments/assets/e44a9507-e1ad-429e-a3c7-ec4158029414)

  - **取込設定**

    <img width="617" height="553" alt="スクリーンショット 2026-09-25 150348" src="https://github.com/user-attachments/assets/7079244d-ddc0-46bc-bc95-026685643af1" />

    - **COM連携** の場合は、`ダイナミクスの場所` で `COM読み取り` を選択してください。
    - **MDB読み取り** でdatadyna.mdbを指定した場合、既定ではAccessアプリの起動を検知すると取得動作を停止します。他のAccessアプリを使うために解除する場合は、`取込設定` の `Access起動時はdatadyna.mdbの取込を停止する（推奨）` をOFFにして保存してください。ダイナミクスの自動識別は行いません。このPCでダイナミクスを同時に起動するとデータ破損のリスクがあります。COM読み取りにはこの設定は適用されません。
    - **取込専用PCを用意する場合**は、datadyna.mdbを指定してください。
    - OQSフォルダ（オンライン資格確認端末のoqsフォルダの共有名）を指定。
    - 薬剤情報の取込期間、取込間隔を指定できます。
    - Viewerとしてしか使用しない場合は、これらの設定は不要です。
    
  - **Viewer設定**
    
     <img width="617" height="553" alt="スクリーンショット 2026-09-25 150423" src="https://github.com/user-attachments/assets/3e683a9c-cedf-4fc4-b0e3-0c16969d1e4c" />

      - `COM連携` の場合はカルテ番号は直接OQSDrugから読み取りますので、ダイナミクスから他社連携で出力する必要はありません。
      - COM連携で薬剤相互作用チェックを行う場合は、`相互作用チェックを行う` をチェックしてください。
      - `エラーメッセージ ポップアップ` をチェックすると、相互作用薬が見つかった場合メッセージを表示します。

     
  - **BulkTool設定**

    <img width="617" height="553" alt="setting4" src="https://github.com/user-attachments/assets/aebd7808-d6c5-40d2-89cf-4b8025c2ac7d" />
 
    - マイナ資格確認アプリや、マイナ資格確認Webで同意・確認を行ったオンライン診療、訪問診療情報や医療扶助の情報を取り込む設定をします。
    - 自動実行をonにすると、起動後一定間隔で自動でBulkToolを実行し、ダイナミクスへの転送もonにしておくとダイナの転送まで自動で行います。
    - Bulk問い合わせはオンライン資格確認サーバーに負荷がかかりますので、あまり取得間隔を短くしすぎないほうがいいと思います。



- **相互作用表示**
  - PostgreSQLモードにすると、`薬歴表示`をしたときに以下のように`相互作用`、`(AI)病態背景 ` のタブが追加されます。
    ![DI5](https://github.com/user-attachments/assets/a85bcf15-7cb8-4d36-9de8-25de023ac3f1)
  - `相互作用` タブを押すと、他院投薬中の薬剤に対する併用禁忌、注意の薬剤をリスト表示します。RSBaseがインストールされていれば、`相互作用相手`列の薬剤ダブルクリックで、その薬剤の添付文書をひらきますが、名前が一致しないと該当なしになることもあります。
  
    ![DI6](https://github.com/user-attachments/assets/cc4cf392-81e4-4cb9-a6fd-712931a1aaec)

  - 薬歴、相互作用どちらでも薬剤右クリックで、添付文書を開くことができます。また、薬剤名をダブルクリックした場合、`設定` → `Viewer設定`で`⑮添付文書表示選択` で選択したほうで添付文書を検索表示します。

    ![DI21](https://github.com/user-attachments/assets/9e6e7875-5fbc-4fc8-a69e-67c79e99ef92)

    ![DI22](https://github.com/user-attachments/assets/c83ecddf-64d8-4c0d-9b3d-5336f5b6bcd5)

    こんな感じの薬剤情報が表示できます。項目ごとにタブにしてあります。
 
    <img width="957" height="974" alt="スクリーンショット 2026-08-28 104753" src="https://github.com/user-attachments/assets/610a3057-bdcd-4ba5-a1b6-012acae17688" />


    ① 検索したい薬剤名を入れると、ファジー検索します。
    
    ② 文書内検索もできます。項目タブをまたいで全文検索できます。
 
      <img width="957" height="974" alt="スクリーンショット 2026-08-28 112324" src="https://github.com/user-attachments/assets/ba17fe17-aa7c-429b-a9ce-851f6ea52163" />


 
    ③ 相互作用薬のリスト表示はこちらでも可能です。
 
      ![y4](https://github.com/user-attachments/assets/4f4b73f7-e780-42f0-b8df-39632e03bd45)
 
      `禁忌リスト（厚労）` は、ダイナミクスのKOROdataに含まれる禁忌リストデータです。
 
      ![y5](https://github.com/user-attachments/assets/bfe362ff-c204-4891-8e48-c2bb541fc6f1)


- **AI推論表示**
  - `(AI)病態背景`は`Ollama`の設定がされている場合機能します。
  - もし、ローカルLLMをつかわず、ChatGPTなど外部汎用LLMを使う場合は、①のテンプレート選択後③のリサイクルマークのボタンを押すとプロンプトを⑥のテキストボックスに個人情報は削除した状態で生成しますので、これをコピーペーストして利用してもよいかと思いますが、汎用AI利用のプライバシーやガイドラインリスクには十分注意ください。
  - ローカルLLMの場合はプロンプト生成後⑤`送信`を押すとAI推論を開始します。数秒から数十秒後に返信が返ってくると⑦のテキストボックスに推論内容が表示されます。
    ![DI7](https://github.com/user-attachments/assets/81cf5ae5-8301-4fb0-be78-36e9a5bf1ac4)
  - **取り込み操作を行うPCの**`設定`で`AI自動検索` を設定したうえで、以下のテンプレート設定で`自動取得` をチェックすると、xml取得後そのテンプレートでプロンプト作成からLLM問い合わせまで自動実行します。履歴はコンボボックスにリスト表示されます。
- **テンプレート編集**
  - ②の鉛筆マークのボタンを押すと、AI問い合わせ用のテンプレート編集画面が開きます。
    ![AI1](https://github.com/user-attachments/assets/5f2f7bdc-f006-4e82-90d9-36e0838c9d09)
  - いくつかプリセットで用意していますが、適宜プロンプト内容など変えてみて変化をみてみてください。ここで`自動取得`にチェックが入ったテンプレートについて、全体設定の`AI自動検索`もチェックされている自動でAI問い合わせを行いますが、あまりたくさんのテンプレートで行うと処理が溜まって回答に時間がかかるようになるので、自動をつけるのはテンプレート一つくらいにしておいてください。 

- **認証、監査、暗号化バックアップ機能**
  - `2.26.12.5`バージョンから**PostgreSQL使用の場合のみ**、
    - ユーザー認証機能（パスワード＋GoogleAuthenticatorを使った2要素認証）
    - 閲覧等の使用ログの監査機能
    - 暗号化鍵ペアによるバックアップファイルの暗号化機能

    が利用できます。設定・解除の方法や利用方法は[こちら](https://github.com/YUKI-ENT/OQSDrug2/blob/main/docs/authentication.md)を参照ください。


## 注意事項と今後の展望
- 薬剤添付文書はPMDAのダウンロードサービスから取得しておりますので、二次配布はお控えください。
- AIプロンプト作成は、固定指示部分と、データぺーロード部分にわかれています。薬剤投与データからスクリプトで慢性急性をスコア化し、その上位のものを選択してペイロードに乗せるようにしているので、臨時的に出された薬や途中で用量変更になった場合などは別処方と認識されて漏れてしまう可能性もあります。あくまで参考程度にとどめてください。
- ローカルLLMは汎用AIに比べて学習量が少ないので、薬剤→病名の関連付けには薬剤添付文書データを利用し、これもペイロードに乗せることで回答の精度をあげています。汎用AI利用時は、`ペイロード`の設定で、`薬効分類` `適応症` のチェックを外してプロンプト作成したほうが回答精度が上がるかもしれません。
- 現在添付文書データの`相互作用` `適応症`などごく一部のデータしか利用していませんが、今後他の項目の表示機能も考えていきたいと思います。ご要望ありましたらDiscussionから提案お願いします。
