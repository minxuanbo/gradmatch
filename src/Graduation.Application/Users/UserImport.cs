namespace Graduation.Application.Users;

public sealed record ImportLine(int Row, string Identity, string Login, string Name, string StudentNo,
    string Major, string EmployeeNo);

public sealed record ImportCandidate(ImportLine Line, NewUser User);

public static class UserImport
{
    public const int MaxRows = 200;

    public static (List<ImportCandidate> Users, List<string> Errors) Validate(
        IReadOnlyList<ImportLine> lines, UserOptions options)
    {
        List<ImportCandidate> users = [];
        List<string> errors = [];
        if (lines.Count is 0 or > MaxRows)
            return (users, [$"请填写 1 至 {MaxRows} 条用户资料。"]);

        var logins = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var students = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var employees = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            int start = errors.Count;
            void Error(string text) => errors.Add($"第 {line.Row} 行：{text}");
            void Check(string value, string label, int length, Dictionary<string, int>? index = null)
            {
                if (value.Length == 0) Error($"请填写{label}。");
                else if (value.Length > length || value.Any(char.IsControl))
                    Error($"{label}不能含换行或控制字符，且不能超过 {length} 个字符。");
                else if (index != null && !index.TryAdd(value, line.Row))
                    Error($"{label}与第 {index[value]} 行重复。");
            }

            Check(line.Login, "登录名", 64, logins);
            Check(line.Name, "姓名", 80);
            long? major = null;
            switch (line.Identity)
            {
                case "学生":
                    Check(line.StudentNo, "学号", 32, students);
                    if (line.EmployeeNo.Length > 0) Error("学生请留空工号。");
                    major = options.Majors.Find(m => m.Name == line.Major)?.Id;
                    if (major == null) Error("请从模板的专业下拉列表选择有效专业。");
                    break;
                case "教师":
                    Check(line.EmployeeNo, "工号", 32, employees);
                    if (line.StudentNo.Length > 0 || line.Major.Length > 0) Error("教师请留空学号和专业。");
                    break;
                default:
                    Error("身份只能选“教师”或“学生”。");
                    continue;
            }
            var role = options.Roles.Find(r => r.Name == line.Identity);
            if (role == null) Error($"“{line.Identity}”角色不可用，请检查角色名称、启用状态与本人改密权限。");
            if (errors.Count == start)
                users.Add(new(line, new(line.Login, line.Name, major == null ? null : line.StudentNo,
                    major, major == null ? line.EmployeeNo : null, role!.Id)));
        }
        return (errors.Count == 0 ? users : [], errors);
    }
}
