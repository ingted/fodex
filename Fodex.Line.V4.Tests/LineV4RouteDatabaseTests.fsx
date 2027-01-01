// Real route decryption against a case-owned database and a short-lived SQL login.
// Never loads the machine's production catalog, keys, credentials or LINE account.
#if INTERACTIVE
#load "LineV4TestSupport.fsx"
#r "PulseTrade.Comm.Security.dll"
#else
module LineV4RouteDatabaseTests
#endif
open System
open System.IO
open System.Text
open System.Text.Json
open System.Security.Cryptography
open Microsoft.Data.SqlClient
open Expecto
open LineV4TestSupport
open PulseTrade.Comm.ResourceNode.Line
open PulseTrade.Comm.ResourceNode.Line.LineContracts

let sql cs text values =
    use connection=new SqlConnection(cs)
    connection.Open()
    use command=new SqlCommand(text,connection)
    for name,value in values do command.Parameters.AddWithValue(name,value) |> ignore
    command.ExecuteNonQuery() |> ignore

/// Generates only disposable test material. The login has a user in this generated
/// database alone; its password is kept in memory/encrypted credential, never logged.
/// Cleanup addresses only this invocation's exact files/login; no directory traversal.
let withCatalog cs action =
    let db=SqlConnectionStringBuilder(cs).InitialCatalog
    if not(db.StartsWith("FodexTestsV300_",StringComparison.Ordinal)) then invalidOp "Expected generated fixture database"
    let suffix=Guid.NewGuid().ToString("N")
    let login="FodexRouteFixture_"+suffix
    let password="Fixture!"+Convert.ToHexString(RandomNumberGenerator.GetBytes 24)
    let folder=Path.Combine("E:/deletable/fodex/00351-iso/route-fixtures",suffix)
    Directory.CreateDirectory folder |> ignore
    let keyPath,publicPath,encryptedPath,catalogPath=Path.Combine(folder,"key.xml"),Path.Combine(folder,"public.xml"),Path.Combine(folder,"sql.enc"),Path.Combine(folder,"catalog.json")
    let master=SqlConnectionStringBuilder(cs)
    master.InitialCatalog<-"master"
    let mutable created=false
    try
        sql master.ConnectionString "DECLARE @sql nvarchar(max)=N'CREATE LOGIN '+QUOTENAME(@login)+N' WITH PASSWORD='+QUOTENAME(@password,'''')+N', CHECK_POLICY=OFF'; EXEC sp_executesql @sql" ["@login",box login;"@password",box password]
        created<-true
        sql cs ("CREATE USER ["+login+"] FOR LOGIN ["+login+"]; ALTER ROLE db_datareader ADD MEMBER ["+login+"];") []
        use key=RSA.Create(2048)
        File.WriteAllText(keyPath,key.ToXmlString true,UTF8Encoding(false))
        File.WriteAllText(publicPath,key.ToXmlString false,UTF8Encoding(false))
        let credential=SqlConnectionStringBuilder(cs)
        credential.IntegratedSecurity<-false
        credential.UserID<-login
        credential.Password<-password
        // A non-special catalog proves the explicit override, rather than the old
        // PTCLineTest_<guid> fallback exception, is what directs the reader.
        PulseTrade.Comm.Security.writeEncryptedTextFile 2048 publicPath encryptedPath credential.ConnectionString None
        let config:Config=
            {Account="test";SourceParticipantId="fixture-source";RecipientParticipantId="fixture-recipient";Generation=1L
             PrivateKeyPath=keyPath;GatewayPublicKeyPath=publicPath;ChannelSecretEncryptedFile=encryptedPath
             DestinationEncryptedFile=encryptedPath;AccessTokenEncryptedFile=encryptedPath;SqlConnectionEncryptedFile=encryptedPath
             PtcsIngressUrl="http://127.0.0.1:1/unused";MediaPublicOrigin="https://example.test/"}
        File.WriteAllText(catalogPath,JsonSerializer.Serialize config,UTF8Encoding(false))
        action db config catalogPath
    finally
        if created then sql master.ConnectionString ("DROP LOGIN ["+login+"]") []
        for path in [keyPath;publicPath;encryptedPath;catalogPath] do if File.Exists path then File.Delete path
        Directory.Delete folder

[<Tests>]
let tests=testSequenced <| testList "LINE v4 route database" [
    testCase "installed instances reject implicit developer defaults and accept a complete explicit configuration" <| fun () ->
        Expect.throws (fun () -> LineV4Options.requireInstalledArguments(LineV4Options.parser.ParseCommandLine [||])) "no installed instance falls back to the developer deployment"
        let values=LineV4Options.defaults.GetAllResults() @
                    [LineV4Options.Line_Route_Database "PTC_InstallerFixture"
                     LineV4Options.Sql_Connection_Encrypted_File "D:/fixture/sql.enc"
                     LineV4Options.Sql_Private_Key_Path "D:/fixture/key.xml"]
        let parsed=LineV4Options.parser.ParseCommandLine(LineV4Options.parser.PrintCommandLineArguments values)
        LineV4Options.requireInstalledArguments parsed
    testCase "installed provider SQL uses selected encrypted authority and explicit database" <| fun () -> withDatabase(fun cs -> withCatalog cs (fun db config _ ->
        let parsed=LineV4Options.parser.ParseCommandLine
                        [|"--database";db;"--sql-connection-encrypted-file";config.SqlConnectionEncryptedFile
                          "--sql-private-key-path";config.PrivateKeyPath|]
        let selected=LineV4Options.encryptedConnectionString parsed config.SqlConnectionEncryptedFile config.PrivateKeyPath |> SqlConnectionStringBuilder
        Expect.equal selected.InitialCatalog db "database is explicit, not an encrypted file's stale catalog"
        Expect.isFalse selected.IntegratedSecurity "the selected encrypted login is retained"
        Expect.isTrue (selected.UserID.StartsWith("FodexRouteFixture_",StringComparison.Ordinal)) "only the case-owned SQL authority is used"
        Expect.isTrue (not(String.IsNullOrWhiteSpace selected.Password)) "the selected credential is present without logging it"))
    testCase "installer mode initializes one real store authority idempotently without a native host" <| fun () -> withDatabase(fun cs -> withCatalog cs (fun db config _ ->
        PulseTrade.Comm.Security.writeEncryptedTextFile 2048 config.GatewayPublicKeyPath config.SqlConnectionEncryptedFile cs None
        let parsed=LineV4Options.parser.ParseCommandLine
                        [|"--initialize-database";"--database";db;"--line-account";"test"
                          "--sql-connection-encrypted-file";config.SqlConnectionEncryptedFile
                          "--sql-private-key-path";config.PrivateKeyPath|]
        let initialize()=
            use result=JsonDocument.Parse(LineV4Host.initializeDatabase parsed |> wait)
            Expect.equal (result.RootElement.GetProperty("schema").GetString()) "fodex.line.installed-store.v1" "structured initializer result"
            result.RootElement.GetProperty("storageIdentity").GetString()
        let first=initialize()
        Expect.equal (initialize()) first "the producer owns one stable storage identity"
        Expect.equal (scalar cs "SELECT COUNT(*) FROM dbo.LineFodexV3OrderedAuthority" |> Convert.ToInt32) 1 "no second authority"
        Expect.equal (scalar cs "SELECT COUNT(*) FROM dbo.LineFodexV3OrderedAdmissions" |> Convert.ToInt32) 0 "no Admit/native work was created"))
    testCase "omitted route database retains the official production and special-test selection rules" <| fun () ->
        let parsed=LineV4Options.parser.ParseCommandLine [||]
        Expect.isNone (parsed.TryGetResult LineV4Options.Line_Route_Database) "no new default overrides deployed catalogs"
        Expect.equal (LineStore.selectDatabase None "FodexTestsV300_not_the_route_db") "PTCLine" "official default is unchanged"
        let special="PTCLineTest_"+Guid.NewGuid().ToString("N")
        Expect.equal (LineStore.selectDatabase None special) special "existing fixture exception remains compatible"
        for invalid in ["";" ";String('x',129);"bad\nname"] do
            Expect.throws (fun () -> LineStore.selectDatabase (Some invalid) "unused" |> ignore) "invalid explicit DB is never silently replaced"
    testCase "explicit reader uses the same isolated database for route authority, decryption and settings fallback" <| fun () -> withDatabase(fun cs -> withCatalog cs (fun db config catalog ->
        sql cs "CREATE TABLE dbo.PtcLineRoute(RouteHandle uniqueidentifier NOT NULL PRIMARY KEY,Account varchar(64) NOT NULL,WrappedKey varbinary(max) NOT NULL,Nonce varbinary(max) NOT NULL,Tag varbinary(max) NOT NULL,Ciphertext varbinary(max) NOT NULL); CREATE TABLE dbo.PtcLineSettings(Account varchar(64),Revision bigint,Enabled bit,DeletedAtUtc datetime2,CredentialReference varchar(64),Generation bigint,AppliedGeneration bigint,SettingsJson nvarchar(max));" []
        let route=Guid.NewGuid()
        let raw=Encoding.UTF8.GetBytes "{\"type\":\"message\",\"message\":{\"type\":\"text\",\"text\":\"isolated route 完整🙂\"}}"
        use store=LineStore.createWithDatabase (Some db) config
        let wrapped,nonce,tag,cipher=LineStore.encryptPayload store raw
        sql cs "INSERT dbo.PtcLineRoute VALUES(@route,'test',@wrapped,@nonce,@tag,@cipher)" ["@route",box route;"@wrapped",box wrapped;"@nonce",box nonce;"@tag",box tag;"@cipher",box cipher]
        use reader=new LineV4Platform.RouteEventReader(catalog,"test",Some db)
        let account,loaded=reader.ReadMetadataAsync(route,ct) |> wait
        try
            Expect.equal account "test" "authoritative route account"
            Expect.sequenceEqual loaded raw "actual encrypted route roundtrip with explicit DB"
        finally CryptographicOperations.ZeroMemory(loaded.AsSpan())
        let media=reader.MediaConnectionStringAsync ct |> wait |> SqlConnectionStringBuilder
        Expect.equal media.InitialCatalog db "settings and subsequent account stores retain the override"
        Expect.throws (fun () -> reader.ReadMetadataAsync(Guid.NewGuid(),ct) |> wait |> ignore) "unknown route cannot use a caller-supplied event"
        sql cs "UPDATE dbo.PtcLineRoute SET Account='another-account'" []
        Expect.throws (fun () -> reader.ReadMetadataAsync(route,ct) |> wait |> ignore) "another account's route remains rejected"))
    testCase "packaged schema readiness requires operator-ignore archive and recovers through the official initializer" <| fun () -> withDatabase(fun cs -> withCatalog cs (fun db config _ ->
        // Provision only this generated DB with the package's actual migrations;
        // the V4 reader never silently migrates a deployment's route database.
        LineSchema.initialize cs
        Expect.equal (scalar cs "SELECT CASE WHEN OBJECT_ID('dbo.PtcLineOperatorIgnoredWorkV1') IS NULL THEN 0 ELSE 1 END" |> Convert.ToInt32) 1 "the active package includes operator-ignore custody schema"
        use store=LineStore.createWithDatabase (Some db) config
        LineStore.validateSchemaAsync store ct |> finish
        sql cs "DROP TABLE dbo.PtcLineOperatorIgnoredWorkV1" []
        Expect.throwsT<InvalidOperationException> (fun () -> LineStore.validateSchemaAsync store ct |> finish) "missing archive is not a ready route database"
        LineSchema.initialize cs
        LineStore.validateSchemaAsync store ct |> finish))
]
#if INTERACTIVE
if runTestsWithCLIArgs [] (fsi.CommandLineArgs |> Array.skip 1) tests<>0 then failwith "LineV4RouteDatabaseTests failed"
#endif
