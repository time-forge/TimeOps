using System.Net;

namespace TimeOps.Security.Rules;

/// <summary>What rules see of a request.</summary>
/// <param name="Path">The decoded path, without the query.</param>
/// <param name="ClientIp">The real client's address, resolved before the rules run; null when unknown.</param>
public readonly record struct RuleRequest(string Path, string Method, IPAddress? ClientIp);
