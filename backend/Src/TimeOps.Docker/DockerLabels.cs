namespace TimeOps.Docker;

/// <summary>The labels Docker Compose puts on what it creates; TimeOps finds a project's containers and volumes by them.</summary>
public static class DockerLabels
{
    public const string ComposeProject = "com.docker.compose.project";
    public const string ComposeService = "com.docker.compose.service";
    public const string ComposeVolume = "com.docker.compose.volume";
}
