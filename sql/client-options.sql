SET XACT_ABORT ON;
BEGIN TRAN;
IF OBJECT_ID(N'[Character].ClientOptions', N'U') IS NULL
CREATE TABLE [Character].ClientOptions (
 CharacterId bigint PRIMARY KEY REFERENCES [Character].Tamer(Id) ON DELETE CASCADE,
 OptionFlags int NOT NULL
);
COMMIT;
