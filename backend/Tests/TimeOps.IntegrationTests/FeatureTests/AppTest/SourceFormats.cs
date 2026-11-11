using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AppTest;

/// <summary>
/// Application sources whose exact bytes must survive encryption, storage and rendering (whitespace, newlines and
/// encoding are part of YAML). Every entry is a valid manifest set; <see cref="Values"/> are valid Helm values.
/// </summary>
internal static class SourceFormats
{
    private const string Tab = "\t";
    private const string Bom = "﻿";

    public static readonly IReadOnlyDictionary<string, string> Manifests = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["multi-doc-comments"] = """
            # leading comment
            ---
            apiVersion: v1
            kind: ConfigMap
            metadata:
              name: one   # trailing comment
            data:
              a: "1"
            ---
            # between documents

            apiVersion: v1
            kind: ConfigMap
            metadata: { name: two }
            data: { b: "2" }

            """,
        ["block-scalars"] = "apiVersion: v1\nkind: ConfigMap\nmetadata:\n  name: blocks\ndata:\n  literal: |\n    line one\n      indented more   \n    last\n\n  stripped: |-\n    no trailing newline\n  folded: >\n    folded\n    text\n\n    paragraph\n",
        ["crlf"] = "apiVersion: v1\r\nkind: ConfigMap\r\nmetadata:\r\n  name: crlf\r\ndata:\r\n  a: |\r\n    x\r\n    y\r\n",
        ["tabs-trailing-spaces"] = $"apiVersion: v1   \nkind: ConfigMap\nmetadata:\n  name: tabs\ndata:\n  t: \"a{Tab}b\"\n  plain: value with{Tab}tab   \n\n\n",
        ["no-final-newline"] = "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: nonl }\ndata: { a: b }",
        ["unicode"] = "apiVersion: v1\nkind: ConfigMap\nmetadata:\n  name: unicode\ndata:\n  vi: \"Tiếng Việt có dấu: ẩ ệ ữ đ\"\n  emoji: \"🚀🔐👍🏽\"\n  cjk: 漢字\n",
        ["bom"] = Bom + "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: bom }\ndata: { a: b }\n",
        ["secret"] = """
            apiVersion: v1
            kind: Secret
            metadata:
              name: db
            type: Opaque
            data:
              password: c3VwZXItc2VjcmV0LXBhc3N3b3JkLTEyMzQ1Njc4OTAtYWJjZGVmZ2hpamtsbW5vcHFyc3R1dnd4eXo=
            stringData:
              url: "postgres://app:p@ss:w0rd!@db:5432/app?sslmode=require"
              json: '{"k":"v","n":[1,2,3]}'
            """,
    };

    public const string Values = "# chart values\r\nauth:\r\n  rootPassword: \"p@ss w0rd ẩ 🔐\"\r\n  tls: |\r\n    -----BEGIN CERTIFICATE-----\r\n    MIIB\r\n    -----END CERTIFICATE-----\r\nreplicaCount: 2   \r\n\r\n";

    public static TheoryData<string> ManifestNames()
    {
        var data = new TheoryData<string>();
        foreach (var name in Manifests.Keys) data.Add(name);
        return data;
    }
}
