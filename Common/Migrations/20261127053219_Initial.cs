using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Common.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BibleBooks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Code = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BibleBooks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BookLabels",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookLabels", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BookOrders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Code = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookOrders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Topics",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Code = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    Title = table.Column<string>(type: "TEXT", nullable: false),
                    Question = table.Column<string>(type: "TEXT", nullable: false),
                    Note = table.Column<string>(type: "TEXT", nullable: false, defaultValue: ""),
                    Kind = table.Column<string>(type: "TEXT", nullable: false, defaultValue: "Noul")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Topics", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "VerseTags",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    Subclassifier = table.Column<string>(type: "TEXT", nullable: false, defaultValue: "", collation: "NOCASE")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VerseTags", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BibleVerses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    BookId = table.Column<int>(type: "INTEGER", nullable: false),
                    Chapter = table.Column<int>(type: "INTEGER", nullable: false),
                    VerseNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    Text = table.Column<string>(type: "TEXT", nullable: false),
                    AccumulatedVerseNumber = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BibleVerses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BibleVerses_BibleBooks_BookId",
                        column: x => x.BookId,
                        principalTable: "BibleBooks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ChapterContexts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    BookId = table.Column<int>(type: "INTEGER", nullable: false),
                    Chapter = table.Column<int>(type: "INTEGER", nullable: false),
                    SummarySoFar = table.Column<string>(type: "TEXT", nullable: false, defaultValue: ""),
                    ImmediateContext = table.Column<string>(type: "TEXT", nullable: false, defaultValue: "")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChapterContexts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChapterContexts_BibleBooks_BookId",
                        column: x => x.BookId,
                        principalTable: "BibleBooks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BookLabelMappings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    BookId = table.Column<int>(type: "INTEGER", nullable: false),
                    BookLabelId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookLabelMappings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BookLabelMappings_BibleBooks_BookId",
                        column: x => x.BookId,
                        principalTable: "BibleBooks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BookLabelMappings_BookLabels_BookLabelId",
                        column: x => x.BookLabelId,
                        principalTable: "BookLabels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BookOrderItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    BookOrderId = table.Column<int>(type: "INTEGER", nullable: false),
                    BookId = table.Column<int>(type: "INTEGER", nullable: false),
                    Order = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookOrderItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BookOrderItems_BibleBooks_BookId",
                        column: x => x.BookId,
                        principalTable: "BibleBooks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BookOrderItems_BookOrders_BookOrderId",
                        column: x => x.BookOrderId,
                        principalTable: "BookOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TopicOptions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TopicId = table.Column<int>(type: "INTEGER", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    Text = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TopicOptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TopicOptions_Topics_TopicId",
                        column: x => x.TopicId,
                        principalTable: "Topics",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "VerseTagParents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TagId = table.Column<int>(type: "INTEGER", nullable: false),
                    ParentTagId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VerseTagParents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VerseTagParents_VerseTags_ParentTagId",
                        column: x => x.ParentTagId,
                        principalTable: "VerseTags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VerseTagParents_VerseTags_TagId",
                        column: x => x.TagId,
                        principalTable: "VerseTags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "VerseTagMappings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    VerseId = table.Column<int>(type: "INTEGER", nullable: false),
                    VerseTagId = table.Column<int>(type: "INTEGER", nullable: false),
                    TagIndex = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VerseTagMappings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VerseTagMappings_BibleVerses_VerseId",
                        column: x => x.VerseId,
                        principalTable: "BibleVerses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VerseTagMappings_VerseTags_VerseTagId",
                        column: x => x.VerseTagId,
                        principalTable: "VerseTags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "VerseTopicAnswers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    VerseId = table.Column<int>(type: "INTEGER", nullable: false),
                    TopicId = table.Column<int>(type: "INTEGER", nullable: false),
                    OptionId = table.Column<int>(type: "INTEGER", nullable: true),
                    Probability = table.Column<decimal>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VerseTopicAnswers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VerseTopicAnswers_BibleVerses_VerseId",
                        column: x => x.VerseId,
                        principalTable: "BibleVerses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VerseTopicAnswers_TopicOptions_OptionId",
                        column: x => x.OptionId,
                        principalTable: "TopicOptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VerseTopicAnswers_Topics_TopicId",
                        column: x => x.TopicId,
                        principalTable: "Topics",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BibleBooks_Code",
                table: "BibleBooks",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BibleBooks_Name",
                table: "BibleBooks",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BibleVerses_BookId_AccumulatedVerseNumber",
                table: "BibleVerses",
                columns: new[] { "BookId", "AccumulatedVerseNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BibleVerses_BookId_Chapter_VerseNumber",
                table: "BibleVerses",
                columns: new[] { "BookId", "Chapter", "VerseNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BookLabelMappings_BookId_BookLabelId",
                table: "BookLabelMappings",
                columns: new[] { "BookId", "BookLabelId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BookLabelMappings_BookLabelId",
                table: "BookLabelMappings",
                column: "BookLabelId");

            migrationBuilder.CreateIndex(
                name: "IX_BookLabels_Name",
                table: "BookLabels",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BookOrderItems_BookId",
                table: "BookOrderItems",
                column: "BookId");

            migrationBuilder.CreateIndex(
                name: "IX_BookOrderItems_BookOrderId_BookId_Order",
                table: "BookOrderItems",
                columns: new[] { "BookOrderId", "BookId", "Order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BookOrders_Code",
                table: "BookOrders",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BookOrders_Name",
                table: "BookOrders",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChapterContexts_BookId_Chapter",
                table: "ChapterContexts",
                columns: new[] { "BookId", "Chapter" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TopicOptions_TopicId_SortOrder",
                table: "TopicOptions",
                columns: new[] { "TopicId", "SortOrder" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TopicOptions_TopicId_Text",
                table: "TopicOptions",
                columns: new[] { "TopicId", "Text" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Topics_Code",
                table: "Topics",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VerseTagMappings_VerseId_TagIndex",
                table: "VerseTagMappings",
                columns: new[] { "VerseId", "TagIndex" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VerseTagMappings_VerseId_VerseTagId",
                table: "VerseTagMappings",
                columns: new[] { "VerseId", "VerseTagId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VerseTagMappings_VerseTagId_VerseId",
                table: "VerseTagMappings",
                columns: new[] { "VerseTagId", "VerseId" });

            migrationBuilder.CreateIndex(
                name: "IX_VerseTagParents_ParentTagId",
                table: "VerseTagParents",
                column: "ParentTagId");

            migrationBuilder.CreateIndex(
                name: "IX_VerseTagParents_TagId_ParentTagId",
                table: "VerseTagParents",
                columns: new[] { "TagId", "ParentTagId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VerseTags_Name_Subclassifier",
                table: "VerseTags",
                columns: new[] { "Name", "Subclassifier" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VerseTopicAnswers_OptionId",
                table: "VerseTopicAnswers",
                column: "OptionId");

            migrationBuilder.CreateIndex(
                name: "IX_VerseTopicAnswers_TopicId_OptionId_Probability",
                table: "VerseTopicAnswers",
                columns: new[] { "TopicId", "OptionId", "Probability" });

            migrationBuilder.CreateIndex(
                name: "IX_VerseTopicAnswers_TopicId_Probability_Noul",
                table: "VerseTopicAnswers",
                columns: new[] { "TopicId", "Probability" },
                filter: "\"OptionId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_VerseTopicAnswers_VerseId_TopicId",
                table: "VerseTopicAnswers",
                columns: new[] { "VerseId", "TopicId" });

            migrationBuilder.CreateIndex(
                name: "IX_VerseTopicAnswers_VerseId_TopicId_Noul",
                table: "VerseTopicAnswers",
                columns: new[] { "VerseId", "TopicId" },
                unique: true,
                filter: "\"OptionId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_VerseTopicAnswers_VerseId_TopicId_OptionId",
                table: "VerseTopicAnswers",
                columns: new[] { "VerseId", "TopicId", "OptionId" },
                unique: true,
                filter: "\"OptionId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BookLabelMappings");

            migrationBuilder.DropTable(
                name: "BookOrderItems");

            migrationBuilder.DropTable(
                name: "ChapterContexts");

            migrationBuilder.DropTable(
                name: "VerseTagMappings");

            migrationBuilder.DropTable(
                name: "VerseTagParents");

            migrationBuilder.DropTable(
                name: "VerseTopicAnswers");

            migrationBuilder.DropTable(
                name: "BookLabels");

            migrationBuilder.DropTable(
                name: "BookOrders");

            migrationBuilder.DropTable(
                name: "VerseTags");

            migrationBuilder.DropTable(
                name: "BibleVerses");

            migrationBuilder.DropTable(
                name: "TopicOptions");

            migrationBuilder.DropTable(
                name: "BibleBooks");

            migrationBuilder.DropTable(
                name: "Topics");
        }
    }
}
