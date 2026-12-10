namespace MingXin.GitDesk.Desktop.Models;

public sealed class PagedResult<T>
{
    public int TotalCount { get; set; }
    public List<T> Items { get; set; } = [];
}

public sealed class WorkspaceDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreationTime { get; set; }
    public DateTime? LastModificationTime { get; set; }
    public int? ResourceCount { get; set; }
}

public sealed class WorkspaceResourceDto
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public int Type { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public string? MetadataJson { get; set; }
    public List<string> Tags { get; set; } = [];
    public bool IsEnabled { get; set; } = true;
}

public sealed class CreateWorkspaceDto
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
}

public sealed class UpdateWorkspaceDto
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class CreateWorkspaceResourceDto
{
    public int Type { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public string? MetadataJson { get; set; }
    public List<string> Tags { get; set; } = [];
}

public sealed class UpdateWorkspaceResourceDto
{
    public int Type { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public string? MetadataJson { get; set; }
    public List<string> Tags { get; set; } = [];
    public bool IsEnabled { get; set; } = true;
}
