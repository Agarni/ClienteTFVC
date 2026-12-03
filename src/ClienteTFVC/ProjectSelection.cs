namespace ClienteTFVC;

internal static class ProjectSelection
{
    public static ProjectInfo? Find(IEnumerable<ProjectInfo> projects, string? projectId) =>
        string.IsNullOrWhiteSpace(projectId) ? null : projects.FirstOrDefault(project => string.Equals(project.Id, projectId, StringComparison.OrdinalIgnoreCase));
}
