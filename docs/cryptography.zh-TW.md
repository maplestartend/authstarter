# Cryptography

> 🌐 [English](./cryptography.md) · **繁體中文**

> encoding 與 encryption、hashing 的差別——以及本專案中各自的實作與測試方式。
> ← 回到 [README](../README.zh-TW.md)。

## 三者的關鍵區別

| | 可還原？ | 需要金鑰？ | 適用於 | 若誤用會 |
|---|---|---|---|---|
| **Encoding**（Base64/Base64Url） | 是 | 否 | 傳輸格式化 | 拿來「藏」資料——它根本不是任何形式的安全機制 |
| **Encryption**（AES‑256‑GCM） | 是，**在有金鑰的前提下** | 是 | 你必須讀回來的資料（PII） | 拿來存密碼（你永遠不需要把密碼讀回來） |
| **Hashing / KDF**（Argon2id） | **否** | salt（+ 選用 pepper） | 密碼、完整性 | 拿來存你必須還原的資料 |

這三者在 AuthStarter 都會出現：不透明（opaque）token 以 base64url **encode**、PII 以 AES‑GCM **encrypt**、密碼以
Argon2id **hash**。用錯工具就是最經典的失誤（例如把密碼「encrypt」到之後還能被 decrypt 回來，或把一個祕密拿去
base64 encode 就宣稱它受到保護）。

## 密碼——Argon2id

實作於 `Argon2PasswordHasher`（一個以 Konscious 為底層的自訂 `IPasswordHasher<AppUser>`），其 PHC 編碼的 hash
由 `Argon2EncodedHash` 負責解析／產生。

- **參數**（`Crypto:PasswordHashing`，對齊 OWASP 建議）：`MemorySizeKib = 65536`（**64 MiB**）、`Iterations = 3`、
  `DegreeOfParallelism = 1`、`SaltSizeBytes = 16`、`HashSizeBytes = 32`。每次 hash 都使用一份全新的 CSPRNG salt。
- **自我描述（self‑describing）的儲存格式。** 儲存的值是完整的 PHC 字串
  `$argon2id$v=19$m=65536,t=3,p=1$<salt>$<hash>`，因此成本參數會**隨著** hash 一起被帶著走。驗證時會以該 hash
  *當初*的成本重新計算——即使你之後調高了成本，舊的 hash 仍然可以驗證通過。
- **透明 rehash。** 當某個已儲存的 hash 在 memory／iterations／parallelism／salt 長度／hash 長度中任一項比目前目標
  更弱時，`NeedsRehash` 會回傳 true。接著 ASP.NET Identity 會在下一次登入成功時重新 hash，於是整批帳號會隨著使用者
  陸續登入而自動升級。
- **常數時間比較。** 重新計算出來的 hash 會以 `CryptographicOperations.FixedTimeEquals` 進行比較。
- **縱深防禦（defense in depth）。** 退化／格式錯誤的已儲存 hash 會被 `TryParse` 中的範圍檢查擋下（拒絕
  `m=0`、`p=0`、空 hash、以及會導致溢位的成本值），而任何 Argon2 例外都會被攔截並映射為 `Failed`——
  一個壞掉的 hash 絕不會以 HTTP 500 的形式外洩出去。
- **選用 pepper。** `Crypto:PasswordPepper`（base64，≥ 16 bytes）會作為 Argon2 的 `KnownSecret` 混入運算——這是一份
  全應用共用、且刻意保存在資料庫**之外**（env／KMS）的祕密。有了 pepper，即使整個 DB 被偷走也無法被暴力破解，
  因為攻擊者手上缺了這份祕密。

> 千萬別用裸的 SHA／MD5 來 hash 密碼——它們很快，而這對密碼儲存來說正好是錯的。Argon2id 是 memory‑hard，
> 所以 GPU／ASIC 攻擊者能取得的優勢會大幅減少。

## 靜態儲存的 PII——AES‑256‑GCM

實作於 `AesGcmFieldEncryptor`（BCL 的 `System.Security.Cryptography.AesGcm`），落地格式由 `FieldCipherCodec` 處理，
並以不透明的 `EncryptedField` 值物件（value object）對外暴露給 domain。目前被加密的欄位有：
`SecureNote.Content`，以及 `AppUser.FullName` / `AppUser.DateOfBirth`。

- **AEAD**——GCM 在一次運算中同時提供機密性（confidentiality）**和**完整性（integrity）。被竄改的 ciphertext
  會通不過 authentication tag 檢查並拋出 `AuthenticationTagMismatchException`，而這個例外**永遠不會被攔截**
  （沒有 null／空值的 fallback——失敗就是失敗）。
- **Nonce**——每次加密都使用一份全新的 **96‑bit CSPRNG** nonce（`RandomNumberGenerator.GetBytes(12)`），
  絕不使用計數器。**Tag**——128‑bit。
- **AAD＝欄位名稱。** associated data 就是欄位名（例如 `"secure_note.content"`）。這會把 ciphertext 綁定到它所屬的
  邏輯欄位：把某個 ciphertext 複製到另一個欄位，decrypt 時 tag 檢查就會失敗。
- **自我描述的 payload**（`bytea`）：

  ```
  [ version(1) | kidLen(1) | keyId(kidLen) | nonce(12) | ciphertext(..) | tag(16) ]
  ```

  最小長度為 31 bytes；若遇到未知的 version、長度為零的 kid、或一個長度連 header + nonce + tag 都容納不下的
  payload，就會拋出 `CryptographicException("Malformed encrypted field payload.")`。內嵌的 `keyId` 讓一把已輪替
  下線的金鑰仍能被選出來用於解密。

> `EncryptedField` 值物件與 encryptor 上的 XML doc 以較非正式的方式把 layout 描述成
> `[keyId | nonce | ciphertext | tag]`；*實際*序列化的 layout 還多了上面所示、位於最前面的 `version` 與 `kidLen`
> bytes（由 `FieldCipherCodec` 處理）。byte 層級精確的格式是那個 6 欄位的版本。

### Nonce 紀律（為什麼這很重要）

對 AES‑GCM 而言，**在同一把金鑰下重複使用 nonce 是災難性的**——它會洩漏 GHASH 的 authentication key，並可能
暴露明文。所以 nonce *永遠*是全新的 CSPRNG 輸出，絕不使用可重置的計數器。使用隨機的 96‑bit nonce 時，
birthday bound 意味著你應該**在同一把金鑰下約達 2³² 次加密之前就充分提早輪替 active DEK**。在這裡輪替的成本
很低（見下一節），所以維持在預算之內只是一項營運上的檢查清單項目，而非需要重新設計。

## 可搜尋的 ciphertext——blind index

GCM ciphertext 是不透明且非確定性（non‑deterministic）的，所以你無法對它建索引、也無法對它做相等比對查詢。
對於那些必須被搜尋的欄位（例如管理員的「用全名找使用者」），AuthStarter 會加上一個 **blind index** 欄位：

- `HmacBlindIndex` 會對正規化後的值（`value.Trim().ToUpperInvariant()`）計算 **HMAC‑SHA256**，產生一個確定性的
  32‑byte tag，與被加密的欄位並存儲存。
- HMAC 金鑰（`Crypto:BlindIndexKey`）與加密用的 DEK 以及 pepper **互相獨立**——攻陷其中一個並不會削弱其他。
- 正規化讓比對對大小寫與空白不敏感；因為儲存與搜尋使用相同的金鑰與相同的正規化，一次精確比對查詢就只是對索引
  欄位做一個簡單的 `bytea =`。

取捨（已明文記錄）：blind index 會揭露*相等性*（兩列若同名，就會共用同一個 index 值）。對一個做精確查詢用的欄位
而言，這是一個被接受、且刻意如此設計的性質——它並不會揭露明文。

## 金鑰管理——envelope encryption

`EnvelopeKeyProvider` 持有一環（ring）以 `kid` 為索引的 **Data Encryption Key（DEK）**：

- 新資料會以 `Crypto:ActiveKeyId`（`CurrentKey`）加密。每把 DEK 都是一把原始的 32‑byte AES‑256 金鑰，以 base64
  祕密的形式提供（在啟動時會被驗證恰好是 32 bytes）。
- 解密時會依據 **ciphertext 中內嵌的 `kid`**（`GetKey(kid)`）挑選金鑰，因此在舊金鑰下寫入的資料在輪替後仍能被
  解密。未知的 `kid` 會拋出 `KeyNotFoundException`。
- **輪替成本很低：** 在 `Crypto:Keys` 加入一把新金鑰、把 `Crypto:ActiveKeyId` 往上調，並保留舊的 id 即可。不需要
  對整批資料重新加密；舊的 ciphertext 會繼續在它自己的 `kid` 下解密，只有新寫入的資料才會使用新的 DEK。

在正式環境（production），**envelope** 模型意味著這些 DEK 本身會被一把**永不離開 KMS／Key Vault 的 KEK**包起來
（wrap）——輪替 KEK 只需要重新包覆那些體積很小的 DEK，永遠不用去動大量資料。（在本樣板中，DEK 是以已解包
的祕密形式直接注入的；包覆這一層是正式部署時的細節。）

## Data Protection——只用於短命狀態

ASP.NET Core 的 **Data Protection**（它的 key ring 大約每 90 天輪替一次）在這裡**只**用於暫時性狀態——
antiforgery、passkey challenge cookie、Identity 的短命 token——**絕不**用於長期靜態儲存的 PII。如果你用
Data Protection 去加密 PII，一次 key‑ring 輪替就可能讓舊的 payload 變得無法解密。長壽命的祕密應該歸於上面所述的
envelope／KMS 模型。

## 快速失敗（fail‑fast）的接線

所有 crypto adapter 都是 **Singleton**（無狀態、執行緒安全——`AesGcm` 是在 `using` 內每次呼叫時建構的）。
一個 `CryptoStartupValidator` hosted service 會在啟動時解析（resolve）每一個 crypto singleton，強迫每個建構子的
設定驗證**在第一個請求之前**執行，於是設定錯誤的金鑰會直接中止開機，而不是稍後才丟出 500。在 Development 環境
下，臨時金鑰（ephemeral‑key）的 fallback 會讓開機在記錄一則警告後仍能成功；在 Production 環境下，缺少或無效的
金鑰會讓啟動停下來。

## 如何測試

`Infrastructure.UnitTests/Crypto` 會演練 round‑trip、竄改偵測（翻轉位元／錯的 AAD／錯的金鑰 → 例外）、
nonce 唯一性、PHC 解析／範圍守衛、rehash 偵測，以及 blind‑index 的確定性＋大小寫／空白正規化。`EncryptedField`
值物件的防禦性複製（defensive copy）與值相等性（value equality）則在 `Domain.UnitTests` 中被涵蓋。端到端方面，
`SecureNotesEndToEndTests` 與 `UsersEndToEndTests` 會透過 API 寫入 PII，斷言資料庫欄位確實存的是**不透明的
`bytea`**，然後再把它讀回並解密。

← 回到 [README](../README.zh-TW.md) · 另見 [`authentication.md`](./authentication.zh-TW.md)
