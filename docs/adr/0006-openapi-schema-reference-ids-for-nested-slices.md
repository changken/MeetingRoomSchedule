# ADR 0006：利用 OpenApiOptions.CreateSchemaReferenceId 解決 Vertical Slice 嵌套類別在 OpenAPI 的命名衝突

- 狀態：Accepted
- 日期：2026-11

## Context

專案採用 Vertical Slice Architecture (VSA)，每一個 Feature 封裝在單一靜態類別中（例如 `CreateRoom`、`CancelBooking`、`CreateEquipment`）。
在該慣例下，每個 Slice 內部的 DTO 與資料合約皆統一命名並嵌套在 Slice 內：
- `CreateRoom.Endpoint.Request`
- `CreateRoom.Response`
- `CreateRoom.Command`

在 ASP.NET Core (.NET 9 / .NET 10) 原生使用的 `Microsoft.AspNetCore.OpenApi` 中，預設的 schema reference ID 產生器（`OpenApiOptions.CreateDefaultSchemaReferenceId`）僅取 Type 的短名稱（即 `Request`、`Response`、`Command`）。
這導致所有 Slice 內部的 Request/Response 在 OpenAPI 文件中全部碰撞成同一個 Schema 名稱，使 Scalar UI 中的 API 文件產生覆蓋、重疊與資料結構衝突。

## Decision

在 `ServiceCollectionExtensions.AddOpenApiWithAuth` 中配置 `options.CreateSchemaReferenceId` 自訂委派：

```csharp
options.CreateSchemaReferenceId = CreateSchemaReferenceId;
```

```csharp
private static string? CreateSchemaReferenceId(JsonTypeInfo typeInfo)
{
    string? id = OpenApiOptions.CreateDefaultSchemaReferenceId(typeInfo);
    if (id is null)
    {
        return null;
    }

    Stack<string> prefixes = new();
    for (Type? declaringType = typeInfo.Type.DeclaringType; declaringType is not null; declaringType = declaringType.DeclaringType)
    {
        if (declaringType.Name != "Endpoint")
        {
            prefixes.Push(declaringType.Name);
        }
    }

    return string.Concat(prefixes) + id;
}
```

- 透過 `declaringType` 往外層層回溯，使用 `Stack<string>` 保證從外到內的前綴順序
- 過濾掉單純作為組織層級的 `Endpoint` 容器類別
- 映射結果範例：
  - `CreateRoom.Endpoint.Request` $\rightarrow$ `CreateRoomRequest`
  - `CreateRoom.Response` $\rightarrow$ `CreateRoomResponse`
  - `CancelBooking.Command` $\rightarrow$ `CancelBookingCommand`
- 非嵌套的獨立全域型別則直接沿用 `OpenApiOptions.CreateDefaultSchemaReferenceId(typeInfo)`

## Considered Options

| 方案 | 不採用的原因 |
|---|---|
| 手動為每個 Slice 的 DTO 取不重複名稱（例如 `CreateRoomRequest`、`CreateRoomResponse`） | 破壞 VSA 單檔封裝的乾淨度與一致性，在同一個類別內重複宣告 Feature 名稱造成冗餘雜訊 |
| 使用 `AddDocumentTransformer` 事後走訪 `Components.Schemas` 並遞迴修補 `$ref` | 程式碼龐大（需要處理 Paths、Operations、Responses、RequestBody、以及 Schemas 內部的屬性與巢狀參考），脆弱且難以維護，極容易漏掉特定組合（如 `allOf`、陣列、字典等） |
| 設定 `options.CreateSchemaReferenceId`（採用） | 微軟官方為此場景設計的原生擴充點，在產生 Schema ID 的當下即完成唯一命名，OpenAPI 生成與內部所有 `$ref` 參照天生一致，程式碼簡潔且零副作用 |

## Consequences

**好處**
- 從源頭解決命名碰撞，不需要額外維護複雜的 Document Transformer。
- 完整保留 Vertical Slice 架構的內部簡潔命名慣例（Slice 內直接寫 `Request`、`Response` 即可）。
- 在 Scalar API 文件中產生具語意、清晰且不衝突的 Schema ID。

**代價**
- 需遵循外層靜態類別為 Feature 名稱的命名慣例；若類別巢狀層級過深前綴會加長（目前透過略過 `Endpoint` 已確保格式為 `{Feature}{DTO}`）。
