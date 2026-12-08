using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YouthCenterWeb.Migrations
{
    /// <inheritdoc />
    public partial class Batch3b_Players_Events : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CupPlayers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TeamId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ShirtNumber = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CupPlayers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CupPlayers_CupTeams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "CupTeams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CupPlayers_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "CupMatchEvents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MatchId = table.Column<int>(type: "int", nullable: false),
                    TeamId = table.Column<int>(type: "int", nullable: false),
                    PlayerId = table.Column<int>(type: "int", nullable: true),
                    RelatedPlayerId = table.Column<int>(type: "int", nullable: true),
                    Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Minute = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CupMatchEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CupMatchEvents_CupMatches_MatchId",
                        column: x => x.MatchId,
                        principalTable: "CupMatches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CupMatchEvents_CupPlayers_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "CupPlayers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CupMatchEvents_CupPlayers_RelatedPlayerId",
                        column: x => x.RelatedPlayerId,
                        principalTable: "CupPlayers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CupMatchEvents_CupTeams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "CupTeams",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CupMatchEvents_MatchId",
                table: "CupMatchEvents",
                column: "MatchId");

            migrationBuilder.CreateIndex(
                name: "IX_CupMatchEvents_PlayerId_Type",
                table: "CupMatchEvents",
                columns: new[] { "PlayerId", "Type" });

            migrationBuilder.CreateIndex(
                name: "IX_CupMatchEvents_RelatedPlayerId",
                table: "CupMatchEvents",
                column: "RelatedPlayerId");

            migrationBuilder.CreateIndex(
                name: "IX_CupMatchEvents_TeamId",
                table: "CupMatchEvents",
                column: "TeamId");

            migrationBuilder.CreateIndex(
                name: "IX_CupPlayers_TeamId_ShirtNumber",
                table: "CupPlayers",
                columns: new[] { "TeamId", "ShirtNumber" },
                unique: true,
                filter: "[ShirtNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CupPlayers_TeamId_UserId",
                table: "CupPlayers",
                columns: new[] { "TeamId", "UserId" },
                unique: true,
                filter: "[UserId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CupPlayers_UserId",
                table: "CupPlayers",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CupMatchEvents");

            migrationBuilder.DropTable(
                name: "CupPlayers");
        }
    }
}
