using System.Globalization;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace TimeOps.Kubernetes.Manifests;

/// <summary>A YAML document over <see cref="YamlLimits"/>: a <see cref="YamlException"/>, so callers answer it like invalid YAML.</summary>
public sealed class YamlLimitException(Mark start, Mark end, string message) : YamlException(start, end, message);

/// <summary>
/// The one way to load YAML into a tree (SEC-57). <see cref="YamlStream"/> builds nodes recursively, so deep nesting
/// overflows the stack and kills the process; and code that walks the tree visits an aliased node once per alias.
/// The limits are checked on each parser event, before the tree goes one level deeper.
/// </summary>
public static class YamlLimits
{
    /// <summary>Nested mappings and sequences; Kubernetes objects (CRD schemas included) and compose files stay far below.</summary>
    public const int MaxDepth = 100;

    /// <summary>Nodes aliases may add to a document when expanded; ordinary anchors add a few, an alias bomb millions.</summary>
    public const int MaxAliasNodes = 100_000;

    /// <summary>Nodes of one stream, aliases expanded: a chart prints as much as its loops make, and every node costs memory.</summary>
    public const int MaxNodes = 1_000_000;

    private const string TooDeepFormat = "YAML is nested deeper than {0} levels.";
    private const string TooManyAliasNodesFormat = "YAML aliases expand to more than {0} nodes.";
    private const string TooManyNodesFormat = "YAML holds more than {0} nodes.";
    private const string AliasNotBeforeMessage = "A YAML alias is used before or inside its anchor.";

    /// <exception cref="YamlException">Invalid YAML, or <see cref="YamlLimitException"/> past a limit.</exception>
    public static YamlStream Load(string yaml)
    {
        // YamlStream's own limit (100 by default) counts the innermost scalar too and throws InvalidOperationException, which
        // callers do not expect: one above ours, so LimitedParser always refuses first.
        var stream = new YamlStream { MaxDepth = MaxDepth + 1 };
        stream.Load(new LimitedParser(new Parser(new StringReader(yaml))));
        return stream;
    }

    /// <summary>
    /// Passes the events through and counts depth, nodes and alias expansion on the way, for the whole stream. An alias
    /// may only name an anchor whose node is complete: YamlStream also resolves an alias forward or into its own open
    /// node, which makes a bomb nobody counted or a cycle every walk follows until the stack overflows.
    /// </summary>
    private sealed class LimitedParser(IParser inner) : IParser
    {
        // Expanded node count of each open collection, and of each anchor of the document once its node is complete.
        private readonly Stack<(AnchorName Anchor, long Nodes)> _open = new();
        private readonly Dictionary<AnchorName, long> _anchors = [];
        private long _aliasNodes;
        private long _nodes;

        public ParsingEvent? Current => inner.Current;

        public bool MoveNext()
        {
            if (!inner.MoveNext()) return false;
            switch (inner.Current)
            {
                case DocumentStart:
                    _anchors.Clear(); // YamlStream resolves aliases within their document only
                    break;
                case NodeEvent { } start and (SequenceStart or MappingStart):
                    if (_open.Count >= MaxDepth)
                        throw new YamlLimitException(start.Start, start.End, string.Format(CultureInfo.InvariantCulture, TooDeepFormat, MaxDepth));
                    // The name now belongs to this open node: an alias of it before the end would be a cycle.
                    if (!start.Anchor.IsEmpty) _anchors.Remove(start.Anchor);
                    Count(start, 1);
                    _open.Push((start.Anchor, 1));
                    break;
                case SequenceEnd or MappingEnd:
                    var (anchor, nodes) = _open.Pop();
                    Complete(anchor, nodes);
                    break;
                case Scalar scalar:
                    Count(scalar, 1);
                    Complete(scalar.Anchor, 1);
                    break;
                case AnchorAlias alias:
                    if (!_anchors.TryGetValue(alias.Value, out var size))
                        throw new YamlLimitException(alias.Start, alias.End, AliasNotBeforeMessage);
                    _aliasNodes += size - 1;
                    if (_aliasNodes > MaxAliasNodes)
                        throw new YamlLimitException(alias.Start, alias.End, string.Format(CultureInfo.InvariantCulture, TooManyAliasNodesFormat, MaxAliasNodes));
                    Count(alias, size);
                    Add(size);
                    break;
            }
            return true;
        }

        private void Count(ParsingEvent at, long nodes)
        {
            _nodes += nodes;
            if (_nodes > MaxNodes)
                throw new YamlLimitException(at.Start, at.End, string.Format(CultureInfo.InvariantCulture, TooManyNodesFormat, MaxNodes));
        }

        private void Complete(AnchorName anchor, long nodes)
        {
            if (!anchor.IsEmpty) _anchors[anchor] = nodes;
            Add(nodes);
        }

        private void Add(long nodes)
        {
            if (_open.Count == 0) return;
            var (anchor, count) = _open.Pop();
            _open.Push((anchor, count + nodes));
        }
    }
}
