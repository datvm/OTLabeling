using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Common.Migrations
{
    /// <inheritdoc />
    public partial class AddVerseTopicAnswersGroupedMaxIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_VerseTopicAnswers_TopicId_VerseId_Probability",
                table: "VerseTopicAnswers",
                columns: new[] { "TopicId", "VerseId", "Probability" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_VerseTopicAnswers_TopicId_VerseId_Probability",
                table: "VerseTopicAnswers");
        }
    }
}
