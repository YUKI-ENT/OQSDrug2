# PostgreSQLのTLSを有効にする（Windows）

この設定はOQSDrugとPostgreSQL間の通信を暗号化し、接続先の身元を検証します。DBユーザー名・パスワード、職員ログイン、バックアップの復旧用キーファイルは引き続き従来どおり使用します。

## 1. 管理者が証明書を用意

既に施設の認証局（CA）がある場合は、接続先のDNS名またはIPアドレスがSANに入ったサーバー証明書と秘密鍵、および信頼するCAのPEM証明書を用意し、手順2へ進みます。

新規作成する場合は、OpenSSL 1.1.1以降を使用できるWindows管理端末で、管理者だけがアクセスできるフォルダーから次の例を実行します。接続欄にIPアドレスを入力している施設は、そのIPアドレスを指定してください。出力先には新しいフォルダー名を指定します。

```powershell
.\docs\New-PostgresTlsCertificate.ps1 -ServerName db.clinic.local -OutputDirectory C:\Private\OQS-TLS -OpenSsl 'C:\Program Files\Git\mingw64\bin\openssl.exe'
```

| ファイル | 置く場所・用途 |
|---|---|
| server.crt と server.key | PostgreSQLサーバーのデータディレクトリ。server.keyはサービスアカウントに読み取りを許可し、一般ユーザーのアクセスを外します。 |
| root.crt | 各OQSDrug端末。例は C:\ProgramData\OQSDrug\TLS\root.crt。管理者が配布・更新し、利用者には読み取りを許可します。 |
| ca.key | CA管理者がパスフレーズとともに安全に保管。端末への配布は不要です。 |

## 2. サーバーでTLSを有効化

SQLの `SHOW data_directory;` と `SHOW config_file;` で場所を確認します。サーバーの既存証明書を使用中の場合はその構成を維持してください。新規構成では postgresql.conf に以下を設定し、設定を再読み込みします。サーバーログと `SHOW ssl;`（on）を確認します。

```conf
ssl = on
ssl_cert_file = 'server.crt'
ssl_key_file = 'server.key'
```

## 3. 各端末で接続確認

Windowsで施設CAを信頼する構成では、管理者が発行元と指紋を確認した root.crt を、利用者の証明書ストアの「信頼されたルート証明機関」に配布します。OQSDrugはWindowsの信頼設定を変更しません。

「PostgreSQL設定」で証明書と同じサーバー名を入力し、「CA証明書を選択」で配布された root.crt を指定します。「TLSでサーバー証明書を検証」のチェックを確認して「接続確認して保存」を押します。成功後は再起動してログインと手動バックアップを確認してください。失敗時はサーバー名、CAファイル、証明書の期限、サーバーのログを確認してください。

すべての端末を切り替えたら、サーバー側でも必要に応じて pg_hba.conf の対象接続を hostssl に限定します。先に一致する host 規則や、後続の平文許可規則に注意してください。

サーバー証明書の有効期間は作成から365日です。期限前に既存CAで新しいサーバー証明書を発行してください。CAを作り直す場合は各端末の信頼設定も更新します。

[PostgreSQLのTLS設定](https://www.postgresql.org/docs/current/ssl-tcp.html) ・ [Npgsqlの証明書検証](https://www.npgsql.org/doc/security.html)
