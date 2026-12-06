using Aspose.Cells;
using Aspose.Cells.Charts;
using Xunit;

namespace Aspose.Cli.Product.Cells.Tests;

/// <summary>
/// Each action of the Cells table that no other test runs makes its one engine call: run on the
/// round-trip workbook, the saved file holds what the engine's call leaves, read back with the
/// engine itself. The workbook's sheet Data holds a table of four regions by Q1 and Q2 in A1:C5,
/// a validation on A2:A5, a conditional formatting on B2:C5, a table at A21:C24, a column chart,
/// a pivot table at H2 and sparklines in F2:F5. The fixture runs the engine in this process,
/// so the cases run licensed only.
/// </summary>
public sealed class CellsTableActionTests
{
    private const string Password = "CELLS_ACTION_PASSWORD";

    private const string Bold = """{"set":"sheet/Data/cell/B2/style","props":{"font.isBold":true}}""";

    private const string Protect = $$$"""{"do":"protect_workbook","args":{"protectionType":"Structure","passwordEnv":"{{{Password}}}"}}""";

    private const string GroupRows = """{"do":"group_rows","args":{"sheet":"sheet/Data","firstRow":2,"lastRow":4,"isHidden":false}}""";

    private const string GroupColumns = """{"do":"group_columns","args":{"sheet":"sheet/Data","firstColumn":"B","lastColumn":"C","isHidden":false}}""";

    private const string Freeze = """{"do":"freeze_panes","args":{"sheet":"sheet/Data","cellName":"B2","freezedRows":1,"freezedColumns":1}}""";

    private const string AddQ2 = """{"do":"add_pivot_field","args":{"pivot":"sheet/Data/pivot/0","fieldType":"Data","fieldName":"Q2"}}""";

    private const string Calculate = """{"do":"calculate_pivot","args":{"pivot":"sheet/Data/pivot/0"}}""";

    public static TheoryData<string> Actions() =>
    [
        "replace", "protect_workbook", "unprotect_workbook", "insert_rows", "delete_rows", "insert_columns", "delete_columns",
        "autofit_rows", "autofit_columns", "group_rows", "ungroup_rows", "group_columns", "ungroup_columns", "remove_duplicates",
        "clear_contents", "clear_formats", "clear_range", "freeze_panes", "unfreeze_panes", "remove_autofilter",
        "remove_validation_area", "remove_conditional_format_area", "clear_sparklines", "set_chart_data", "add_pivot_field",
        "calculate_pivot", "refresh_pivot", "resize_table", "add_conditional_format_area",
    ];

    [Theory]
    [MemberData(nameof(Actions))]
    public void Action_LeavesWhatItsEngineCallLeaves(string action)
    {
        CellsFixture.RequireLicense();
        using var fixture = new CellsFixture();
        string input = CellsTableRoundTripTests.Book(fixture);
        string chart;
        using (var book = new Workbook(input))
        {
            chart = $"sheet/Data/chart/{(uint)book.Worksheets["Data"].Charts[0].ChartObject.Id}";
        }

        Environment.SetEnvironmentVariable(Password, "workbook-pass");
        (string ops, Func<Workbook, bool> holds) = action switch
        {
            "replace" => Case("""{"do":"replace","args":{"placeHolder":"East","newValue":"Eastern","matchEntireCellContents":true}}""",
                static w => Data(w)["A2"].StringValue == "Eastern"),
            "protect_workbook" => Case(Protect, static w => w.Settings.ProtectionType == ProtectionType.Structure && w.IsWorkbookProtectedWithPassword),
            "unprotect_workbook" => Case($$$"""{{{Protect}}},{"do":"unprotect_workbook","args":{"passwordEnv":"{{{Password}}}"}}""",
                static w => w.Settings.ProtectionType == ProtectionType.None && !w.IsWorkbookProtectedWithPassword),
            "insert_rows" => Case("""{"do":"insert_rows","args":{"sheet":"sheet/Data","row":2,"totalRows":2}}""",
                static w => Data(w)["A2"].Type == CellValueType.IsNull && Data(w)["A4"].StringValue == "East"),
            "delete_rows" => Case("""{"do":"delete_rows","args":{"sheet":"sheet/Data","row":2,"totalRows":1}}""",
                static w => Data(w)["A2"].StringValue == "West"),
            "insert_columns" => Case("""{"do":"insert_columns","args":{"sheet":"sheet/Data","column":"A","totalColumns":1}}""",
                static w => Data(w)["A1"].Type == CellValueType.IsNull && Data(w)["B1"].StringValue == "Region"),
            "delete_columns" => Case("""{"do":"delete_columns","args":{"sheet":"sheet/Data","column":"A","totalColumns":1}}""",
                static w => Data(w)["A1"].StringValue == "Q1"),
            "autofit_rows" => Case("""{"set":"sheet/Data/cell/A3/style","props":{"font.doubleSize":40}},{"do":"autofit_rows","args":{"sheet":"sheet/Data","startRow":3,"endRow":3}}""",
                static w => Data(w).GetRowHeight(2) > 30),
            "autofit_columns" => Case("""{"set":"sheet/Data/cell/A3","props":{"value":"A region with a much longer name"}},{"do":"autofit_columns","args":{"sheet":"sheet/Data","firstColumn":"A","lastColumn":"A"}}""",
                static w => Data(w).GetColumnWidth(0) > 20),
            "group_rows" => Case(GroupRows, static w => Data(w).Rows[1].GroupLevel == 1 && Data(w).Rows[3].GroupLevel == 1),
            "ungroup_rows" => Case($$$"""{{{GroupRows}}},{"do":"ungroup_rows","args":{"sheet":"sheet/Data","firstRow":2,"lastRow":4}}""",
                static w => Data(w).Rows[1].GroupLevel == 0 && Data(w).Rows[3].GroupLevel == 0),
            "group_columns" => Case(GroupColumns, static w => Data(w).Columns[1].GroupLevel == 1 && Data(w).Columns[2].GroupLevel == 1),
            "ungroup_columns" => Case($$$"""{{{GroupColumns}}},{"do":"ungroup_columns","args":{"sheet":"sheet/Data","firstColumn":"B","lastColumn":"C"}}""",
                static w => Data(w).Columns[1].GroupLevel == 0 && Data(w).Columns[2].GroupLevel == 0),
            "remove_duplicates" => Case("""{"set":"sheet/Data/cell/A3","props":{"value":"East"}},{"do":"remove_duplicates","args":{"range":"sheet/Data/range/A1:C5","hasHeaders":true,"columnOffsets":[0]}}""",
                static w => Data(w)["A2"].StringValue == "East" && Data(w)["A3"].StringValue == "North" && Data(w)["A4"].StringValue == "South"),
            "clear_contents" => Case($$$"""{{{Bold}}},{"do":"clear_contents","args":{"range":"sheet/Data/range/B2:C5"}}""",
                static w => Data(w)["B2"].Type == CellValueType.IsNull && Data(w)["B2"].GetStyle().Font.IsBold),
            "clear_formats" => Case($$$"""{{{Bold}}},{"do":"clear_formats","args":{"range":"sheet/Data/range/B2:C5"}}""",
                static w => Data(w)["B2"].DoubleValue == 10 && !Data(w)["B2"].GetStyle().Font.IsBold),
            "clear_range" => Case($$$"""{{{Bold}}},{"do":"clear_range","args":{"range":"sheet/Data/range/B2:C5"}}""",
                static w => Data(w)["B2"].Type == CellValueType.IsNull && !Data(w)["B2"].GetStyle().Font.IsBold),
            "freeze_panes" => Case(Freeze, static w => w.Worksheets["Data"].GetFreezedPanes(out _, out _, out int rows, out int columns) && rows == 1 && columns == 1),
            "unfreeze_panes" => Case($$$"""{{{Freeze}}},{"do":"unfreeze_panes","args":{"sheet":"sheet/Data"}}""",
                static w => !w.Worksheets["Data"].GetFreezedPanes(out _, out _, out _, out _)),
            "remove_autofilter" => Case("""{"set":"sheet/Data","props":{"autoFilter.range":"A1:C5"}},{"do":"remove_autofilter","args":{"sheet":"sheet/Data"}}""",
                static w => string.IsNullOrEmpty(w.Worksheets["Data"].AutoFilter.Range)),
            "remove_validation_area" => Case("""{"do":"remove_validation_area","args":{"sheet":"sheet/Data","area":"A2:A3"}}""",
                static w => w.Worksheets["Data"].Validations.GetValidationInCell(1, 0) is null && w.Worksheets["Data"].Validations.GetValidationInCell(3, 0) is not null),
            "remove_conditional_format_area" => Case("""{"do":"remove_conditional_format_area","args":{"sheet":"sheet/Data","area":"B2:B5"}}""",
                static w => Data(w)["B3"].GetFormatConditions() is null or [] && Data(w)["C3"].GetFormatConditions() is [_, ..]),
            "clear_sparklines" => Case("""{"do":"clear_sparklines","args":{"sheet":"sheet/Data","area":"F2:F5"}}""",
                static w => w.Worksheets["Data"].SparklineGroups.Cast<SparklineGroup>().Sum(static group => group.Sparklines.Count) == 0),
            "set_chart_data" => Case($$$"""{"do":"set_chart_data","args":{"chart":"{{{chart}}}","area":"B1:C5","isVertical":true}}""",
                static w => w.Worksheets["Data"].Charts[0].NSeries.Count == 2),
            "add_pivot_field" => Case(AddQ2, static w => w.Worksheets["Data"].PivotTables[0].DataFields.Count == 2),
            "calculate_pivot" => Case($$$"""{{{AddQ2}}},{{{Calculate}}}""", static w => PivotCells(w).Any(static cell => cell.StringValue == "Sum of Q2")),
            "refresh_pivot" => Case($$$"""{"set":"sheet/Data/cell/B2","props":{"value":999}},{"do":"refresh_pivot","args":{"pivot":"sheet/Data/pivot/0"}},{{{Calculate}}}""",
                static w => PivotCells(w).Any(static cell => cell.Type == CellValueType.IsNumeric && cell.DoubleValue == 999)),
            "resize_table" => Case("""{"do":"resize_table","args":{"table":"sheet/Data/table/0","area":"A21:C25","hasHeaders":true}}""",
                static w => w.Worksheets["Data"].ListObjects[0].EndRow == 24),
            _ => Case("""{"do":"add_conditional_format_area","args":{"conditionalFormatting":"sheet/Data/conditionalFormatting/0","area":"E2:E5"}}""",
                static w => Data(w)["E3"].GetFormatConditions() is [_, ..]),
        };
        string output = fixture.File("out.xlsx");

        try
        {
            CellsEditResult result = CellsEdit.Run(fixture.Session, CellsFixture.Edit(input, output, $$"""{"ops":[{{ops}}]}"""));

            Assert.Contains(action, result.Ops.Select(static op => op.Do));
            using var saved = new Workbook(output);
            Assert.True(holds(saved), $"{action} did not leave what its engine call leaves");
        }
        finally
        {
            Environment.SetEnvironmentVariable(Password, null);
        }

        static (string, Func<Workbook, bool>) Case(string ops, Func<Workbook, bool> holds) => (ops, holds);
    }

    private static Aspose.Cells.Cells Data(Workbook workbook) => workbook.Worksheets["Data"].Cells;

    /// <summary>The cells of H1:N20, where the pivot table at H2 lays itself out.</summary>
    private static IEnumerable<Cell> PivotCells(Workbook workbook) =>
        from row in Enumerable.Range(0, 20) from column in Enumerable.Range(7, 7) select Data(workbook)[row, column];
}
