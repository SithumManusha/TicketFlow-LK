using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TicketFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPromoCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "DiscountLkr",
                table: "orders",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "PromoCode",
                table: "orders",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PromoCodeId",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SubtotalLkr",
                table: "orders",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            // Orders made before promo codes existed: subtotal = what they paid.
            migrationBuilder.Sql(@"UPDATE orders SET ""SubtotalLkr"" = ""TotalLkr"";");

            migrationBuilder.CreateTable(
                name: "promo_codes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    PercentOff = table.Column<int>(type: "integer", nullable: true),
                    AmountOffLkr = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    MaxUses = table.Column<int>(type: "integer", nullable: true),
                    UsedCount = table.Column<int>(type: "integer", nullable: false),
                    ValidFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ValidTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_promo_codes", x => x.Id);
                    table.CheckConstraint("ck_promo_codes_one_discount", "(\"PercentOff\" IS NULL) <> (\"AmountOffLkr\" IS NULL)");
                    table.CheckConstraint("ck_promo_codes_percent", "\"PercentOff\" IS NULL OR \"PercentOff\" BETWEEN 1 AND 100");
                    table.CheckConstraint("ck_promo_codes_used", "\"UsedCount\" >= 0");
                    table.ForeignKey(
                        name: "FK_promo_codes_events_EventId",
                        column: x => x.EventId,
                        principalTable: "events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_orders_PromoCodeId",
                table: "orders",
                column: "PromoCodeId");

            migrationBuilder.CreateIndex(
                name: "ux_promo_codes_event_code",
                table: "promo_codes",
                columns: new[] { "EventId", "Code" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_orders_promo_codes_PromoCodeId",
                table: "orders",
                column: "PromoCodeId",
                principalTable: "promo_codes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_orders_promo_codes_PromoCodeId",
                table: "orders");

            migrationBuilder.DropTable(
                name: "promo_codes");

            migrationBuilder.DropIndex(
                name: "IX_orders_PromoCodeId",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "DiscountLkr",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PromoCode",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "PromoCodeId",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "SubtotalLkr",
                table: "orders");
        }
    }
}
