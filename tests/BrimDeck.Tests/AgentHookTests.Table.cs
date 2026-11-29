using BrimDeck.Core;
using BrimDeck.Core.Agents;

// The settings page's table of the tools: for each tool, the lines it shows and where each line's approvals and questions are
// answered, and how many steps are left to do in the tool once it is turned on.
internal static partial class AgentHookTests
{
    private static void Table(Action<string, bool> check)
    {
        const AgentAnswer N = AgentAnswer.None, T = AgentAnswer.Notice, B = AgentAnswer.Both, C = AgentAnswer.Choice;
        // Each tool's lines as the page draws them: the app (null: the whole tool), approvals, questions; then its steps.
        var expected = new (string Id, (string? App, AgentAnswer Approvals, AgentAnswer Questions)[] Rows, int Steps)[]
        {
            ("claude", [(null, B, B)], 0),
            ("codex", [(null, C, T)], 1),
            ("antigravity", [(null, N, T)], 0),
            ("cursor", [(null, N, N)], 0),
            ("codeagent", [(null, B, C)], 0),
            ("qoder", [("命令行", B, B), ("桌面版", B, C), ("IDE", C, T)], 0),
            ("qoder-cn", [("命令行", B, B), ("桌面版", B, C), ("IDE", C, T)], 0),
            ("workbuddy", [(null, C, N)], 0),
            ("workbuddy-ai", [(null, C, T)], 0),
            ("opencode", [("1.x", B, B), ("2.x", B, T)], 1),
            ("kimi", [(null, T, T)], 1),
            ("commandcode", [(null, C, C)], 1),
            ("mimo", [(null, B, B)], 1),
            ("trae", [(null, T, T)], 2),
            ("trae-cn", [(null, T, T)], 2),
            ("zcode", [(null, B, C)], 0)
        };
        string language = Loc.Language;
        Loc.Use(Loc.Chinese);
        try
        {
            check("Table: the catalog lists the tools in the table's order", AgentHarnesses.All.Select(h => h.Id).SequenceEqual(expected.Select(e => e.Id)));
            foreach (var (id, rows, steps) in expected)
            {
                var harness = AgentHarnesses.Find(id)!;
                var shown = harness.Rows.Select(row => (row.Name?.Invoke(), row.Approvals, row.Questions)).ToArray();
                check($"Table: {id} shows its lines as the design has them", shown.SequenceEqual(rows));
                check($"Table: {id} lists {steps} step(s) to do in the tool", harness.Steps.Count == steps && harness.Steps.All(step => step().EndsWith('。')));
                // A choice is kept by the tool's id, one for each column, and offered only where the tool holds its prompt back.
                check($"Table: {id} offers a choice only where it holds its prompt back, at most one in each column",
                    harness.Rows.Count(row => row.Approvals == C) == (harness.HoldsApprovals ? 1 : 0)
                    && harness.Rows.Count(row => row.Questions == C) == (harness.HoldsQuestions ? 1 : 0));
            }
            // Under each name, nothing but the apps the hooks cover; only WorkBuddy and WorkBuddy AI name the CodeBuddy Code inside.
            check("Table: the coverage under each name lists the covered apps and nothing else",
                AgentHarnesses.All.Where(h => h.Id is not ("workbuddy" or "workbuddy-ai")).All(h => !h.Components().Contains('（') && !h.Components().Contains('。'))
                && AgentHarnesses.Find("mimo")!.Components() == "命令行" && AgentHarnesses.Find("zcode")!.Components() == "桌面版"
                && AgentHarnesses.Find("workbuddy")!.Components() == "桌面版（内置 CodeBuddy Code）"
                && AgentHarnesses.Find("workbuddy-ai")!.Components() == "桌面版（内置 CodeBuddy Code）");
            check("Table: the coverage under each name is short, and Codex notes its plan mode's questions",
                AgentHarnesses.Find("claude")!.Components() == "命令行、桌面版、IDE 扩展" && AgentHarnesses.Find("qoder")!.Components() == "命令行、桌面版、IDE"
                && AgentHarnesses.Find("codex")!.Rows[0].QuestionsNote?.Invoke() == "计划模式下提问时岛上显示提醒，需在 Codex 中回答");
        }
        finally { Loc.Use(language); }
    }
}
