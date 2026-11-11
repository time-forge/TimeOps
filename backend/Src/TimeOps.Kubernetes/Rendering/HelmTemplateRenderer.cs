namespace TimeOps.Kubernetes.Rendering;

/// <summary>
/// Charts through <c>helm template</c> (like Argo CD); plain YAML without helm. Values go to a private temp file
/// (0600), deleted afterwards, never on the command line.
/// </summary>
public sealed class HelmTemplateRenderer(HelmOptions options) : IManifestRenderer
{
    private const string Template = "template";
    private const string RepoFlag = "--repo";
    private const string VersionFlag = "--version";
    private const string NamespaceFlag = "-n";
    private const string ValuesFlag = "-f";
    private const string IncludeCrds = "--include-crds";
    private const string KubeVersionFlag = "--kube-version";
    private const string ValuesPrefix = "timeops-values-";
    private const string ValuesSuffix = ".yaml";

    private readonly HelmCli _helm = new(options);

    public async Task<RenderResult> RenderAsync(RenderRequest request, CancellationToken ct)
    {
        if (request.Source == ChartSourceType.Yaml) return RawYamlRenderer.Render(request.Yaml ?? "");

        var valuesFile = Path.Combine(Path.GetTempPath(), ValuesPrefix + Guid.NewGuid().ToString("N") + ValuesSuffix);
        try
        {
            await using (var stream = new FileStream(valuesFile, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
            }))
            await using (var writer = new StreamWriter(stream))
            {
                await writer.WriteAsync(request.ValuesYaml ?? "");
            }

            var args = new List<string> { Template, request.ReleaseName, request.Chart ?? "" };
            if (request.Source == ChartSourceType.HelmRepo && !string.IsNullOrEmpty(request.RepoUrl)) args.AddRange([RepoFlag, request.RepoUrl]);
            if (!string.IsNullOrEmpty(request.Version)) args.AddRange([VersionFlag, request.Version]);
            args.AddRange([NamespaceFlag, request.Namespace, ValuesFlag, valuesFile, IncludeCrds]);
            if (!string.IsNullOrEmpty(request.KubeVersion)) args.AddRange([KubeVersionFlag, request.KubeVersion]);

            return RawYamlRenderer.Render(await _helm.RunAsync(args, new Secrets.ValueMask(request.SensitiveValues ?? []), ct));
        }
        finally
        {
            File.Delete(valuesFile);
        }
    }
}
