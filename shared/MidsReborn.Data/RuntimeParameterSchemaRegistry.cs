namespace MidsReborn.Data;

public enum RuntimeParameterValueKind
{
    Number = 0,
    Integer = 1,
    Boolean = 2,
    Text = 3,
    Table = 4
}

public sealed record RuntimeParameterFieldSchema(
    string Name,
    RuntimeParameterValueKind Kind,
    bool Required = true,
    int? Rows = null,
    int? Columns = null);

public sealed record RuntimeParameterCategorySchema(
    RuntimeParameterCategory Category,
    IReadOnlyList<RuntimeParameterFieldSchema> Fields,
    bool UsesDynamicCombatBands = false);

/// <summary>
/// Names and dimensions consumed by the package runtime. Release validation uses
/// this registry to prevent a block containing an arbitrary value named "fixture"
/// from satisfying a required provider-data category.
/// </summary>
public static class RuntimeParameterSchemaRegistry
{
    private static readonly IReadOnlyDictionary<RuntimeParameterCategory, RuntimeParameterCategorySchema> Schemas =
        new RuntimeParameterCategorySchema[]
        {
            Schema(RuntimeParameterCategory.ServerScalars,
                Number("base_to_hit")),
            Schema(RuntimeParameterCategory.MovementAndPerception,
                Number("base_fly_speed"), Number("base_jump_speed"), Number("base_jump_height"),
                Number("base_run_speed"), Number("base_perception"), Number("max_fly_speed"),
                Number("max_jump_speed"), Number("max_jump_height"), Number("max_run_speed"),
                Number("max_max_fly_speed"), Number("max_max_jump_speed"), Number("max_max_run_speed")),
            Schema(RuntimeParameterCategory.CombatLevelBounds,
                Number("pvp_to_hit_mod"), Number("pvp_elusivity_mod"),
                new RuntimeParameterFieldSchema("player_to_hit_level_mod", RuntimeParameterValueKind.Table,
                    Rows: 1, Columns: null)),
            new RuntimeParameterCategorySchema(RuntimeParameterCategory.CombatModifierTables,
            [
                new RuntimeParameterFieldSchema("player_team_bands", RuntimeParameterValueKind.Table,
                    Rows: null, Columns: 2),
                new RuntimeParameterFieldSchema("player_higher_to_hit", RuntimeParameterValueKind.Table,
                    Rows: null, Columns: null),
                new RuntimeParameterFieldSchema("player_higher_magnitude", RuntimeParameterValueKind.Table,
                    Rows: null, Columns: null),
                new RuntimeParameterFieldSchema("player_higher_duration", RuntimeParameterValueKind.Table,
                    Rows: null, Columns: null),
                new RuntimeParameterFieldSchema("player_higher_accuracy", RuntimeParameterValueKind.Table,
                    Rows: null, Columns: null),
                new RuntimeParameterFieldSchema("player_lower_to_hit", RuntimeParameterValueKind.Table,
                    Rows: null, Columns: null),
                new RuntimeParameterFieldSchema("player_lower_magnitude", RuntimeParameterValueKind.Table,
                    Rows: null, Columns: null),
                new RuntimeParameterFieldSchema("player_lower_duration", RuntimeParameterValueKind.Table,
                    Rows: null, Columns: null),
                new RuntimeParameterFieldSchema("player_lower_accuracy", RuntimeParameterValueKind.Table,
                    Rows: null, Columns: null),
                new RuntimeParameterFieldSchema("villain_higher_to_hit", RuntimeParameterValueKind.Table,
                    Rows: 1, Columns: null),
                new RuntimeParameterFieldSchema("villain_higher_magnitude", RuntimeParameterValueKind.Table,
                    Rows: 1, Columns: null),
                new RuntimeParameterFieldSchema("villain_higher_duration", RuntimeParameterValueKind.Table,
                    Rows: 1, Columns: null),
                new RuntimeParameterFieldSchema("villain_higher_accuracy", RuntimeParameterValueKind.Table,
                    Rows: 1, Columns: null),
                new RuntimeParameterFieldSchema("villain_lower_to_hit", RuntimeParameterValueKind.Table,
                    Rows: 1, Columns: null),
                new RuntimeParameterFieldSchema("villain_lower_magnitude", RuntimeParameterValueKind.Table,
                    Rows: 1, Columns: null),
                new RuntimeParameterFieldSchema("villain_lower_duration", RuntimeParameterValueKind.Table,
                    Rows: 1, Columns: null),
                new RuntimeParameterFieldSchema("villain_lower_accuracy", RuntimeParameterValueKind.Table,
                    Rows: 1, Columns: null)
            ], UsesDynamicCombatBands: true),
            Schema(RuntimeParameterCategory.EnhancementDiversification,
                Table("thresholds", 4, 3)),
            Schema(RuntimeParameterCategory.EnhancementEffectiveness,
                Table("mult_to", 1, 4), Table("mult_do", 1, 4), Table("mult_so", 1, 4),
                Table("mult_ho", 1, 4), Table("mult_io", 53, 4)),
            Schema(RuntimeParameterCategory.EnhancementExemplarScaling,
                new RuntimeParameterFieldSchema("combat_levels", RuntimeParameterValueKind.Table, Rows: null, Columns: 5),
                Text("combat_levels_columns", required: false)),
            Schema(RuntimeParameterCategory.EnhancementGrades, Text("grades")),
            Schema(RuntimeParameterCategory.EnhancementSpecialTypes, Text("special_types")),
            Schema(RuntimeParameterCategory.EnhancementSetTaxonomy, Text("set_types")),
            Schema(RuntimeParameterCategory.Origins, Text("origins")),
            Schema(RuntimeParameterCategory.IncarnateBranches,
                Text("enabled"),
                Integer("no_shifts_max_enemy_relative_level", required: false),
                Integer("alpha_eligible_max_enemy_relative_level", required: false),
                Integer("incarnate_max_enemy_relative_level", required: false))
        }.ToDictionary(schema => schema.Category);

    public static IReadOnlyCollection<RuntimeParameterCategorySchema> All { get; } = Schemas.Values
        .OrderBy(schema => schema.Category)
        .ToArray();

    public static bool TryGet(RuntimeParameterCategory category, out RuntimeParameterCategorySchema schema) =>
        Schemas.TryGetValue(category, out schema!);

    private static RuntimeParameterCategorySchema Schema(
        RuntimeParameterCategory category,
        params RuntimeParameterFieldSchema[] fields) => new(category, fields);

    private static RuntimeParameterFieldSchema Number(string name, bool required = true) =>
        new(name, RuntimeParameterValueKind.Number, required);

    private static RuntimeParameterFieldSchema Integer(string name, bool required = true) =>
        new(name, RuntimeParameterValueKind.Integer, required);

    private static RuntimeParameterFieldSchema Text(string name, bool required = true) =>
        new(name, RuntimeParameterValueKind.Text, required);

    private static RuntimeParameterFieldSchema Table(string name, int rows, int columns, bool required = true) =>
        new(name, RuntimeParameterValueKind.Table, required, rows, columns);
}
