namespace TimeOps.Domains.Entities;

/// <summary>
/// What a role may do inside a workspace, as <c>feature.action</c>. Every member may read, so there is no permission for
/// it. The list is code, because each one only means something where code checks it; which role holds which one is data
/// (<see cref="RolePermission"/>). Values are stored and sent to clients: never change one once released.
/// <para>
/// A new permission (say <c>apps.approve</c>): a constant here, in <see cref="All"/>, and the check. Admins have it at
/// once; other roles only when it is granted.
/// </para>
/// </summary>
public static class Permissions
{
    public const int MaxLength = 64;

    /// <summary>Docker and Kubernetes applications.</summary>
    public static class Apps
    {
        /// <summary>Plan, apply, start, stop, restart and cancel what is already configured.</summary>
        public const string Deploy = "apps.deploy";

        /// <summary>The same in a protected environment.</summary>
        public const string DeployProtected = "apps.deploy_protected";

        /// <summary>Create, change, uninstall, delete. Close to root on the host: a compose file or chart can mount its disk.</summary>
        public const string Edit = "apps.edit";
    }

    public static class Builds
    {
        public const string Run = "builds.run";
    }

    public static class Pipelines
    {
        /// <summary>Create, change, delete. Starting one needs <see cref="Builds.Run"/>.</summary>
        public const string Edit = "pipelines.edit";
    }

    public static class Repositories
    {
        public const string Edit = "repositories.edit";
    }

    /// <summary>Servers and the provisioning runs on them.</summary>
    public static class Servers
    {
        public const string Edit = "servers.edit";
    }

    /// <summary>Docker hosts and their containers, images, volumes and networks.</summary>
    public static class Docker
    {
        public const string Edit = "docker.edit";
    }

    /// <summary>Clusters and the objects on them.</summary>
    public static class Clusters
    {
        public const string Edit = "clusters.edit";
    }

    public static class Domains
    {
        public const string Edit = "domains.edit";
    }

    public static class Environments
    {
        public const string Edit = "environments.edit";
    }

    /// <summary>A shell on a server, in a pod or in a container.</summary>
    public static class Terminal
    {
        public const string Use = "terminal.use";
    }

    /// <summary>Server files over SFTP, reading included.</summary>
    public static class Files
    {
        public const string Use = "files.use";
    }

    public static class Secrets
    {
        /// <summary>See values; names are visible to every member.</summary>
        public const string Reveal = "secrets.reveal";
        public const string Edit = "secrets.edit";
    }

    public static class Variables
    {
        /// <summary>Change them; names and values are visible to every member.</summary>
        public const string Edit = "variables.edit";
    }

    public static class Credentials
    {
        public const string Edit = "credentials.edit";
    }

    /// <summary>The workspace itself: its name and settings.</summary>
    public static class Workspace
    {
        public const string Edit = "workspace.edit";
    }

    public static IReadOnlyList<string> All { get; } =
    [
        Apps.Deploy, Apps.DeployProtected, Apps.Edit, Builds.Run, Pipelines.Edit, Repositories.Edit, Servers.Edit, Docker.Edit, Clusters.Edit,
        Domains.Edit, Environments.Edit, Terminal.Use, Files.Use, Secrets.Reveal, Secrets.Edit, Variables.Edit, Credentials.Edit, Workspace.Edit,
    ];

    public static bool IsKnown(string permission) => All.Contains(permission);
}
