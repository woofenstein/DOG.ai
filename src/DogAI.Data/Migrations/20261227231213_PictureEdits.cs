using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DogAI.Data.Migrations
{
    /// <summary>
    /// A kept picture can be one made out of another picture (M45 step 5): what it was made for, and in a table of their
    /// own the very pictures it was made from. Every row from before was drawn from its prompt and has neither.
    /// <para>
    /// Pictures is rebuilt as <c>PicturePreviews</c> and <c>PictureKinds</c> did, for the same reason: a column added with
    /// ALTER TABLE lands behind the image, and SQLite walks a large value's whole chain of pages to reach any column
    /// behind it, so every list would read every picture. The old table takes <c>Letterings_picture_ad</c> with it: that
    /// trigger is created again here, beside the new one for the sources. The next column on Pictures is added the same way,
    /// with both.
    /// </para>
    /// </summary>
    public partial class PictureEdits : Migration
    {
        private const string Columns =
            "\"Id\", \"OwnerKind\", \"OwnerId\", \"ImageWidth\", \"ImageHeight\", \"ImageBytes\", \"Checkpoint\", \"Vae\", \"Prediction\", " +
            "\"Prompt\", \"NegativePrompt\", \"Width\", \"Height\", \"Seed\", \"Steps\", \"Sampler\", \"Scheduler\", \"Guidance\", \"ClipSkip\", " +
            "\"Loras\", \"Hires\", \"CreatedAt\", \"Kind\", \"TextEncoder\", \"FlowShift\"";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The triggers on Messages, Characters and Personas name the table; they are put back at the end.
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS Pictures_message_ad;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS Pictures_character_ad;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS Pictures_persona_ad;");
            // Its own would go with the table; dropped first, so that nothing can remove a lettering meanwhile.
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS Letterings_picture_ad;");

            migrationBuilder.Sql(
                "CREATE TABLE \"Pictures_new\" (" +
                "\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_Pictures\" PRIMARY KEY AUTOINCREMENT, " +
                "\"OwnerKind\" TEXT NOT NULL, " +
                "\"OwnerId\" INTEGER NOT NULL, " +
                "\"ImageWidth\" INTEGER NOT NULL, " +
                "\"ImageHeight\" INTEGER NOT NULL, " +
                "\"ImageBytes\" INTEGER NOT NULL, " +
                "\"Checkpoint\" TEXT NOT NULL, " +
                "\"Vae\" TEXT NULL, " +
                "\"Prediction\" INTEGER NOT NULL, " +
                "\"Prompt\" TEXT NOT NULL, " +
                "\"NegativePrompt\" TEXT NOT NULL, " +
                "\"Width\" INTEGER NOT NULL, " +
                "\"Height\" INTEGER NOT NULL, " +
                "\"Seed\" INTEGER NOT NULL, " +
                "\"Steps\" INTEGER NOT NULL, " +
                "\"Sampler\" TEXT NOT NULL, " +
                "\"Scheduler\" TEXT NULL, " +
                "\"Guidance\" REAL NOT NULL, " +
                "\"ClipSkip\" INTEGER NULL, " +
                "\"Loras\" TEXT NOT NULL, " +
                "\"Hires\" TEXT NULL, " +
                "\"CreatedAt\" TEXT NOT NULL, " +
                "\"Kind\" TEXT NOT NULL DEFAULT 'Sdxl', " +
                "\"TextEncoder\" TEXT NULL, " +
                "\"FlowShift\" REAL NULL, " +
                "\"EditTask\" TEXT NULL, " +
                "\"Preview\" BLOB NULL, " +
                "\"Image\" BLOB NOT NULL);");
            migrationBuilder.Sql(
                $"INSERT INTO \"Pictures_new\" ({Columns}, \"EditTask\", \"Preview\", \"Image\") " +
                $"SELECT {Columns}, NULL, \"Preview\", \"Image\" FROM \"Pictures\";");

            // The new table goes on counting ids where the old one stopped, so the id of a removed picture is never
            // given to another one (a passage remembers its picture by id).
            migrationBuilder.Sql("DELETE FROM sqlite_sequence WHERE name = 'Pictures_new';");
            migrationBuilder.Sql("INSERT INTO sqlite_sequence (name, seq) SELECT 'Pictures_new', seq FROM sqlite_sequence WHERE name = 'Pictures';");

            migrationBuilder.Sql("DROP TABLE \"Pictures\";");
            migrationBuilder.Sql("ALTER TABLE \"Pictures_new\" RENAME TO \"Pictures\";");
            migrationBuilder.Sql("CREATE INDEX \"IX_Pictures_OwnerKind_OwnerId\" ON \"Pictures\" (\"OwnerKind\", \"OwnerId\");");

            // The same three rules as the Pictures migration: a deleted message, character or persona takes its pictures along.
            migrationBuilder.Sql(
                "CREATE TRIGGER Pictures_message_ad AFTER DELETE ON Messages BEGIN " +
                "DELETE FROM Pictures WHERE OwnerKind = 'message' AND OwnerId = old.Id; END;");
            migrationBuilder.Sql(
                "CREATE TRIGGER Pictures_character_ad AFTER DELETE ON Characters BEGIN " +
                "DELETE FROM Pictures WHERE OwnerKind = 'character' AND OwnerId = old.Id; END;");
            migrationBuilder.Sql(
                "CREATE TRIGGER Pictures_persona_ad AFTER DELETE ON Personas BEGIN " +
                "DELETE FROM Pictures WHERE OwnerKind = 'persona' AND OwnerId = old.Id; END;");
            migrationBuilder.Sql(
                "CREATE TRIGGER Letterings_picture_ad AFTER DELETE ON Pictures BEGIN " +
                "DELETE FROM Letterings WHERE PictureId = old.Id; END;");

            migrationBuilder.CreateTable(
                name: "PictureSources",
                columns: table => new
                {
                    PictureId = table.Column<long>(type: "INTEGER", nullable: false),
                    Position = table.Column<int>(type: "INTEGER", nullable: false),
                    Width = table.Column<int>(type: "INTEGER", nullable: false),
                    Height = table.Column<int>(type: "INTEGER", nullable: false),
                    Bytes = table.Column<int>(type: "INTEGER", nullable: false),
                    Image = table.Column<byte[]>(type: "BLOB", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PictureSources", x => new { x.PictureId, x.Position });
                });
            // No foreign key, for the reason Letterings gives: a rebuild of Pictures would take the rows along.
            migrationBuilder.Sql(
                "CREATE TRIGGER PictureSources_picture_ad AFTER DELETE ON Pictures BEGIN " +
                "DELETE FROM PictureSources WHERE PictureId = old.Id; END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS PictureSources_picture_ad;");
            migrationBuilder.DropTable(
                name: "PictureSources");
            // SQLite's own way (EF would rebuild the table, and its triggers name it). A kept edit then reads as a picture
            // drawn from its instruction: it is still there to look at, but would not be made again.
            migrationBuilder.Sql("ALTER TABLE \"Pictures\" DROP COLUMN \"EditTask\";");
        }
    }
}
