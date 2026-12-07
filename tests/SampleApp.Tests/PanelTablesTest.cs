using System.Net;
using DotBlaze;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Filters;
using SampleApp.Database.Seeders;
using SampleApp.Models;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class PanelTablesTest(BlogApp app) : IClassFixture<BlogApp>
{
    Task<User> UserFor(string email) => app.Run(() => User.Where(u => u.Email == email).FirstOrFail());

    async Task<(HttpClient Browser, User User)> SeededUser(string email)
    {
        var browser = await app.SignUp(email);
        var user = await UserFor(email);
        await app.Run(() => CatalogProductSeeder.Seed(user.Id));
        return (browser, user);
    }

    Task<CatalogProduct> Product(long userId, string name) =>
        app.Run(() => CatalogProduct.Where(p => p.UserId == userId && p.Name == name).FirstOrFail());

    [Fact]
    public void Formatting_helpers_format_and_sanitize()
    {
        Assert.Equal("$1,299.50", Formatting.Money(1299.5, "USD"));
        Assert.Equal("1,200", Formatting.Numeric(1200));
        Assert.Equal("3.5", Formatting.Numeric(3.456, 1));
        Assert.Equal("Hello...", Formatting.Limit("Hello world", 5));
        Assert.Equal("<b>bold</b>alert(1)", Formatting.SanitizeHtml("<b onclick=\"x()\">bold</b><script>alert(1)</script>"));
        Assert.True(Formatting.IsSafeUrl("/admin/posts"));
        Assert.True(Formatting.IsSafeUrl("https://example.test"));
        Assert.False(Formatting.IsSafeUrl("javascript:alert(1)"));
        Assert.False(Formatting.IsSafeUrl("//evil.test"));
        Assert.True(Formatting.IsCssColor("#a855f7"));
        Assert.False(Formatting.IsCssColor("red;background:url(x)"));
    }

    [Fact]
    public void Query_builder_state_is_whitelisted_and_validated()
    {
        var builder = QueryBuilder.Make().Constraints(TextConstraint.Make("Name"), NumberConstraint.Make("Price"));
        var valid = QueryBuilder.Serialize([[new QueryRule("Price", "gt", "100", "")]]);
        Assert.Null(builder.Validate(new Dictionary<string, string> { ["queryBuilder"] = valid }));
        Assert.True(builder.IsActive(new Dictionary<string, string> { ["queryBuilder"] = valid }));
        var unknown = QueryBuilder.Serialize([[new QueryRule("UserId", "equals", "1", "")]]);
        Assert.NotNull(builder.Validate(new Dictionary<string, string> { ["queryBuilder"] = unknown }));
        var badOperator = QueryBuilder.Serialize([[new QueryRule("Name", "sql", "x", "")]]);
        Assert.NotNull(builder.Validate(new Dictionary<string, string> { ["queryBuilder"] = badOperator }));
        var badNumber = QueryBuilder.Serialize([[new QueryRule("Price", "gt", "abc", "")]]);
        Assert.NotNull(builder.Validate(new Dictionary<string, string> { ["queryBuilder"] = badNumber }));
        Assert.NotNull(builder.Validate(new Dictionary<string, string> { ["queryBuilder"] = "{not json" }));
    }

    [Fact]
    public void Editable_columns_validate_their_rules()
    {
        var stock = TextInputColumn.Make("Stock").Numeric().Rules("required", "integer", "min:0");
        Assert.Null(stock.Validate("12"));
        Assert.NotNull(stock.Validate("-1"));
        Assert.NotNull(stock.Validate("1.5"));
        Assert.NotNull(stock.Validate(""));
        var status = SelectColumn.Make("Status").Options(CatalogProduct.Statuses);
        Assert.Null(status.Validate("draft"));
        Assert.NotNull(status.Validate("deleted"));
        var toggle = ToggleColumn.Make("IsVisible");
        Assert.NotNull(toggle.Validate("maybe"));
        Assert.Throws<ArgumentException>(() => TextInputColumn.Make("Stock").Rules("regex:.*"));
    }

    [Fact]
    public async Task Empty_state_action_seeds_the_catalog()
    {
        var browser = await app.SignUp("tables-empty@example.test");
        var list = await browser.GetStringAsync("/admin/products");
        Assert.Contains("No products yet", list);
        Assert.Contains("Seed demo products", list);
        var live = await LiveDriver.Find(browser, "/admin/products", "panel::resource-page");
        Assert.Equal(HttpStatusCode.Forbidden, (await live.Call("RunEmptyStateAction", "unknown")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await live.Call("RunEmptyStateAction", "seed")).StatusCode);
        Assert.Contains("Showing 1 to 10 of 24 results", live.Html);
        Assert.Contains("(24 records)", live.Html);
        Assert.Contains("All records", live.Html);
    }

    [Fact]
    public async Task Default_posts_list_keeps_the_empty_state_text()
    {
        var browser = await app.SignUp("tables-posts-empty@example.test");
        var list = await browser.GetStringAsync("/admin/posts");
        Assert.Contains(">No records found<", list);
    }

    [Fact]
    public async Task Editable_columns_save_through_the_live_table_with_authorization()
    {
        var (browser, user) = await SeededUser("tables-edit@example.test");
        var (_, other) = await SeededUser("tables-edit-other@example.test");
        var product = await Product(user.Id, "Aurora Headphones");
        var foreign = await Product(other.Id, "Aurora Headphones");
        var live = await LiveDriver.Find(browser, "/admin/products", "panel::resource-page");

        await live.Call("UpdateColumnState", product.Id.ToString(), "Stock", "77");
        Assert.Equal(77, (await Product(user.Id, "Aurora Headphones")).Stock);
        await live.Call("UpdateColumnState", product.Id.ToString(), "Status", "archived");
        Assert.Equal("archived", (await Product(user.Id, "Aurora Headphones")).Status);
        await live.Call("UpdateColumnState", product.Id.ToString(), "IsVisible", "false");
        Assert.False((await Product(user.Id, "Aurora Headphones")).IsVisible);

        await live.Call("UpdateColumnState", product.Id.ToString(), "Stock", "-3");
        Assert.Equal(77, (await Product(user.Id, "Aurora Headphones")).Stock);
        await live.Call("UpdateColumnState", product.Id.ToString(), "Status", "deleted");
        Assert.Equal("archived", (await Product(user.Id, "Aurora Headphones")).Status);

        // Only declared editable columns, and only the user's own records.
        Assert.False((await live.Call("UpdateColumnState", product.Id.ToString(), "UserId", other.Id.ToString())).IsSuccessStatusCode);
        Assert.False((await live.Call("UpdateColumnState", product.Id.ToString(), "Name", "Renamed")).IsSuccessStatusCode);
        Assert.False((await live.Call("UpdateColumnState", foreign.Id.ToString(), "Stock", "1")).IsSuccessStatusCode);
        Assert.Equal(user.Id, (await Product(user.Id, "Aurora Headphones")).UserId);
        Assert.Equal(foreign.Stock, (await Product(other.Id, "Aurora Headphones")).Stock);
    }

    [Fact]
    public async Task Filters_query_builder_grouping_and_page_size_apply()
    {
        var (browser, _) = await SeededUser("tables-filters@example.test");
        var live = await LiveDriver.Find(browser, "/admin/products", "panel::resource-page");

        await live.Set(new Dictionary<string, object?> { ["FilterValues.Status"] = "draft" });
        Assert.Contains("(5 records)", live.Html);
        Assert.Contains("Status: Draft", live.Html);
        await live.Call("RemoveTableFilter", "Status");
        Assert.Contains("(24 records)", live.Html);

        await live.Set(new Dictionary<string, object?> { ["FilterLists.Category"] = new[] { "audio", "home" } });
        Assert.Contains("(9 records)", live.Html);
        await live.Call("ResetTableFilters");
        Assert.Contains("(24 records)", live.Html);

        await live.Call("AddQueryRule", "queryBuilder", 0, "Price");
        await live.Set(new Dictionary<string, object?> { ["QueryBuilderData.queryBuilder.0.o"] = "gte", ["QueryBuilderData.queryBuilder.0.v"] = "1000" });
        Assert.Contains("(2 records)", live.Html);
        Assert.Contains("Nimbus Laptop 16", live.Html);
        Assert.DoesNotContain("Smart Lamp", live.Html);
        Assert.False((await live.Call("AddQueryRule", "queryBuilder", 0, "UserId")).IsSuccessStatusCode);
        await live.Call("RemoveQueryRule", "queryBuilder", 0);
        Assert.Contains("(24 records)", live.Html);

        await live.Set(new Dictionary<string, object?> { ["PerPage"] = "25" });
        Assert.Contains("Showing 1 to 24 of 24 results", live.Html);
        Assert.False((await live.Set(new Dictionary<string, object?> { ["PerPage"] = "7" })).IsSuccessStatusCode);

        live = await LiveDriver.Find(browser, "/admin/products", "panel::resource-page");
        await live.Set(new Dictionary<string, object?> { ["TableGroup"] = "Category" });
        Assert.Contains("Category: Audio", live.Html);
        Assert.Contains("Subtotal", live.Html);
        Assert.False((await live.Set(new Dictionary<string, object?> { ["TableGroup"] = "UserId" })).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Get_fallback_reads_page_size_group_and_column_search()
    {
        var (browser, _) = await SeededUser("tables-get@example.test");
        var page = await browser.GetStringAsync("/admin/products?perPage=25");
        Assert.Contains("Showing 1 to 24 of 24 results", page);
        page = await browser.GetStringAsync("/admin/products?group=Status");
        Assert.Contains("Status: Archived", page);
        page = await browser.GetStringAsync("/admin/products?search.Sku=SKU-1000");
        Assert.Contains("(1 records)", page);
        Assert.Contains("Aurora Headphones", page);
    }

    [Fact]
    public async Task Catalog_is_scoped_to_the_owner_and_summaries_use_all_records()
    {
        var (browser, _) = await SeededUser("tables-scope@example.test");
        await SeededUser("tables-scope-other@example.test");
        var page = await browser.GetStringAsync("/admin/products?perPage=all");
        Assert.Contains("(24 records)", page);
        Assert.Contains("$8,137.99", page);   // the sum of the user's prices only
    }

    [Fact]
    public async Task Custom_data_tables_search_sort_filter_and_paginate_in_memory()
    {
        var browser = await app.SignUp("tables-custom@example.test");
        var page = await browser.GetStringAsync("/admin/supplier-catalog");
        Assert.Contains("Showing 1 to 5 of 8 results", page);
        Assert.Contains("SUP-001", page);
        Assert.DoesNotContain("SUP-008", page);

        var live = await LiveDriver.Find(browser, "/admin/supplier-catalog", "panel::resource-page");
        await live.Set(new Dictionary<string, object?> { ["Search"] = "battery" });
        Assert.Contains("(1 records)", live.Html);
        Assert.Contains("Spare battery", live.Html);
        await live.Set(new Dictionary<string, object?> { ["Search"] = "" });
        await live.Call("SortBy", "Price");
        await live.Call("SortBy", "Price");
        Assert.True(live.Html.IndexOf("Linen cover", StringComparison.Ordinal) < live.Html.IndexOf("Copper cable", StringComparison.Ordinal) || !live.Html.Contains("Copper cable"));
        await live.Set(new Dictionary<string, object?> { ["FilterValues.InStock"] = "true" });
        Assert.Contains("(7 records)", live.Html);
        Assert.False((await live.Call("UpdateColumnState", "1", "Name", "x")).IsSuccessStatusCode);
    }

    [Fact]
    public void Tables_reject_invalid_configuration()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Table<CatalogProduct>.Make().Paginated(0));
        Assert.Throws<ArgumentException>(() => Table<CatalogProduct>.Make().Poll("1s;alert(1)"));
        var table = Table<CatalogProduct>.Make().PaginationPageOptions(6, 12, Table<CatalogProduct>.AllRecords);
        Assert.Equal(6, table.PerPage(new TableState()));
        Assert.Equal(0, table.PerPage(new TableState { PerPage = "all" }));
        Assert.Throws<ArgumentException>(() => table.PerPage(new TableState { PerPage = "13" }));
    }
}
