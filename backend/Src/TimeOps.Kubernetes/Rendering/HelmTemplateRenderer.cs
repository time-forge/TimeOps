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
    /// <summary>
    /// Local charts come from a repository the user does not have to trust: their values.schema.json may <c>$ref</c> URLs
    /// or files, which helm would resolve from this host. Charts from Helm / OCI repositories keep schema validation.
    /// </summary>
    private const string SkipSchemaValidation = "--skip-schema-validation";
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
            args.AddRange([NamespaceFlag, request.Namespace]);
            foreach (var file in request.ValueFiles ?? []) args.AddRange([ValuesFlag, file]);
            args.AddRange([ValuesFlag, valuesFile, IncludeCrds]);
            if (request.Source == ChartSourceType.LocalChart) args.Add(SkipSchemaValidation);
            if (!string.IsNullOrEmpty(request.KubeVersion)) args.AddRange([KubeVersionFlag, request.KubeVersion]);

            return RawYamlRenderer.Render(await _helm.RunAsync(args, new Secrets.ValueMask(request.SensitiveValues ?? []), ct));
        }
        finally
        {
            File.Delete(valuesFile);
        }
    }
}
