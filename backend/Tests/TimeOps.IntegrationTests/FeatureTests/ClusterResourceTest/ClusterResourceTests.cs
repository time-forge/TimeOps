using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Application.Features.Clusters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Contracts.ClusterResources;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Kubernetes.Resources;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.ClusterResourceTest;

public sealed class ClusterResourceTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Ns() => "ns-" + Guid.NewGuid().ToString("N")[..10];

    private static string Url(TestWorkspace ws, Guid clusterId, string relative) =>
        ws.Url($"{ClusterEndpoints.Group}/{clusterId}/resources/{relative.TrimStart('/')}");

    private async Task<(TestWorkspace Ws, Guid ClusterId)> ClusterAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        return (ws, (await ClusterRequests.ImportAsync(ws)).Id);
    }

    [Fact]
    public async Task ListPods_MapsStatusReadyRestartsUsageAndApp()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        var appId = Guid.NewGuid();
        api.Kube.Put($"/api/v1/namespaces/{ns}/pods/web-1", $$"""
            apiVersion: v1
            kind: Pod
            metadata:
              name: web-1
              uid: u1
              creationTimestamp: "2026-11-01T10:00:00Z"
              labels: { timeops.io/app: "{{appId}}" }
              ownerReferences: [{ kind: ReplicaSet, name: web-abc }]
            spec: { nodeName: node-1, containers: [{ name: app, image: web:1 }, { name: sidecar, image: s:1 }] }
            status:
              phase: Running
              podIP: 10.42.0.5
              qosClass: Burstable
              containerStatuses:
                - { name: app, ready: true, restartCount: 2, state: { running: {} } }
                - { name: sidecar, ready: false, restartCount: 5, state: { waiting: { reason: CrashLoopBackOff } } }
            """);
        api.Kube.On("GET", $"/apis/metrics.k8s.io/v1beta1/namespaces/{ns}/pods", HttpStatusCode.OK, $$$"""
            {"items":[{"metadata":{"name":"web-1","namespace":"{{{ns}}}"},"containers":[{"usage":{"cpu":"250m","memory":"64Mi"}},{"usage":{"cpu":"1500000n","memory":"1Mi"}}]}]}
            """);

        var list = await ApiAssert.Success<ResourceListResponse<PodSummary>>(await ws.Client.GetAsync(Url(ws, clusterId, $"pods?namespace={ns}"), Ct));

        var pod = Assert.Single(list.Items);
        Assert.Equal(("web-1", ns, appId), (pod.Meta.Name, pod.Meta.Namespace, pod.Meta.AppId));
        Assert.Equal(new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc), pod.Meta.CreatedAt);
        Assert.Equal(("CrashLoopBackOff", 1, 2, 7), (pod.Status, pod.ReadyContainers, pod.TotalContainers, pod.Restarts));
        Assert.Equal(("10.42.0.5", "node-1", "ReplicaSet"), (pod.PodIp, pod.NodeName, pod.OwnerKind));
        Assert.Equal(["app", "sidecar"], pod.Containers);
        Assert.Equal("Burstable", pod.QosClass);
        Assert.Equal([
            new PodContainerSummary("app", ContainerState.Running, true, null, null, 2),
            new PodContainerSummary("sidecar", ContainerState.Waiting, false, "CrashLoopBackOff", null, 5),
        ], pod.ContainerStates);
        Assert.Equal((252L, 65L * 1024 * 1024), (pod.CpuUsageMillicores!.Value, pod.MemoryUsageBytes!.Value));
        Assert.True(list.MetricsAvailable);
        Assert.False(list.Truncated);
    }

    [Fact]
    public async Task ListPods_StartedNativeSidecar_IsRunningNotInit()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        // CNPG with the Barman Cloud plugin: a finished init container, then the plugin as a native sidecar.
        api.Kube.Put($"/api/v1/namespaces/{ns}/pods/postgres-1", """
            apiVersion: v1
            kind: Pod
            metadata: { name: postgres-1 }
            spec:
              initContainers: [{ name: bootstrap-controller }, { name: plugin-barman-cloud, restartPolicy: Always }]
              containers: [{ name: postgres }]
            status:
              phase: Running
              initContainerStatuses:
                - { name: bootstrap-controller, ready: true, restartCount: 0, state: { terminated: { reason: Completed, exitCode: 0 } } }
                - { name: plugin-barman-cloud, ready: true, started: true, restartCount: 0, state: { running: {} } }
              containerStatuses: [{ name: postgres, ready: true, restartCount: 0, state: { running: {} } }]
            """);
        api.Kube.Put($"/api/v1/namespaces/{ns}/pods/plain-1", """
            apiVersion: v1
            kind: Pod
            metadata: { name: plain-1 }
            spec: { initContainers: [{ name: wait }], containers: [{ name: app }] }
            status:
              phase: Pending
              initContainerStatuses: [{ name: wait, ready: false, started: true, restartCount: 0, state: { running: {} } }]
            """);

        var list = await ApiAssert.Success<ResourceListResponse<PodSummary>>(await ws.Client.GetAsync(Url(ws, clusterId, $"pods?namespace={ns}"), Ct));

        Assert.Equal("Running", Assert.Single(list.Items, p => p.Meta.Name == "postgres-1").Status);
        Assert.Equal("Init:0/1", Assert.Single(list.Items, p => p.Meta.Name == "plain-1").Status);
    }

    [Fact]
    public async Task ListPods_CompletedJobPod_ContainerTerminatedWithExitCode()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        api.Kube.Put($"/api/v1/namespaces/{ns}/pods/job-1", """
            apiVersion: v1
            kind: Pod
            metadata: { name: job-1, ownerReferences: [{ kind: Job, name: migrate }] }
            spec: { containers: [{ name: run }, { name: later }] }
            status:
              phase: Succeeded
              qosClass: BestEffort
              containerStatuses: [{ name: run, ready: false, restartCount: 0, state: { terminated: { reason: Completed, exitCode: 0 } } }]
            """);

        var list = await ApiAssert.Success<ResourceListResponse<PodSummary>>(await ws.Client.GetAsync(Url(ws, clusterId, $"pods?namespace={ns}"), Ct));

        var pod = Assert.Single(list.Items);
        Assert.Equal(("Completed", "Job", "migrate", "BestEffort"), (pod.Status, pod.OwnerKind, pod.OwnerName, pod.QosClass));
        Assert.Equal([
            new PodContainerSummary("run", ContainerState.Terminated, false, "Completed", 0, 0),
            new PodContainerSummary("later", ContainerState.Unknown, false, null, null, 0),
        ], pod.ContainerStates);
    }

    [Fact]
    public async Task ListPods_MetricsServerMissing_ListsWithoutUsage()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        api.Kube.Put($"/api/v1/namespaces/{ns}/pods/a", "apiVersion: v1\nkind: Pod\nmetadata: { name: a }\nstatus: { phase: Pending }");
        api.Kube.On("GET", $"/apis/metrics.k8s.io/v1beta1/namespaces/{ns}/pods", HttpStatusCode.ServiceUnavailable,
            """{"kind":"Status","status":"Failure","reason":"ServiceUnavailable","code":503}""");

        var list = await ApiAssert.Success<ResourceListResponse<PodSummary>>(await ws.Client.GetAsync(Url(ws, clusterId, $"pods?namespace={ns}"), Ct));

        Assert.Equal("Pending", Assert.Single(list.Items).Status);
        Assert.False(list.MetricsAvailable);
        Assert.Null(list.Items[0].CpuUsageMillicores);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task ListSecrets_ReturnsKeyNamesAndSizes_NeverValues()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        api.Kube.Put($"/api/v1/namespaces/{ns}/secrets/db", """
            apiVersion: v1
            kind: Secret
            metadata:
              name: db
              annotations: { kubectl.kubernetes.io/last-applied-configuration: '{"data":{"password":"aHVudGVyMg=="}}' }
            type: Opaque
            data: { password: aHVudGVyMg== }
            """);

        var response = await ws.Client.GetAsync(Url(ws, clusterId, $"secrets?namespace={ns}"), Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        var list = await ApiAssert.Success<ResourceListResponse<SecretSummary>>(response);

        Assert.DoesNotContain("aHVudGVyMg", body, StringComparison.Ordinal);
        var secret = Assert.Single(list.Items);
        Assert.Equal("Opaque", secret.Type);
        Assert.Equal([new SecretKeySummary("password", 7)], secret.Keys);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task ListSecrets_ItemsWithoutKind_LikeARealList_StillHideValues()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        // A real SecretList: only the list has a kind, its items do not.
        api.Kube.On("GET", $"/api/v1/namespaces/{ns}/secrets", HttpStatusCode.OK, $$$$"""
            {"kind":"SecretList","apiVersion":"v1","metadata":{},"items":[
              {"metadata":{"name":"db","namespace":"{{{{ns}}}}","uid":"u-db"},"type":"Opaque","data":{"password":"aHVudGVyMg=="},"stringData":{"x":"plain"}}]}
            """);

        var response = await ws.Client.GetAsync(Url(ws, clusterId, $"secrets?namespace={ns}"), Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        var list = await ApiAssert.Success<ResourceListResponse<SecretSummary>>(response);

        Assert.DoesNotContain("aHVudGVyMg", body, StringComparison.Ordinal);
        Assert.DoesNotContain("plain", body, StringComparison.Ordinal);
        Assert.Equal([new SecretKeySummary("password", 7), new SecretKeySummary("x", 5)], Assert.Single(list.Items).Keys);
    }

    [Fact]
    public async Task ListNodes_CountsPodsAndReadsRoles()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        var node = "node-" + Guid.NewGuid().ToString("N")[..8];
        // The stub answers /api/v1/nodes from a fixed route: replace it with this test's node.
        api.Kube.On("GET", "/api/v1/nodes", HttpStatusCode.OK, $$$$"""
            {"kind":"NodeList","metadata":{},"items":[{"metadata":{"name":"{{{{node}}}}","labels":{"node-role.kubernetes.io/control-plane":"true","node-role.kubernetes.io/master":"true"}},
              "status":{"conditions":[{"type":"Ready","status":"True"}],"addresses":[{"type":"InternalIP","address":"10.0.0.4"}],
                "capacity":{"cpu":"4","memory":"8Gi","pods":"110"},"nodeInfo":{"kubeletVersion":"v1.33.1+k3s1","osImage":"Ubuntu 24.04"}}}]}
            """);
        api.Kube.Put($"/api/v1/namespaces/{ns}/pods/p1", $"apiVersion: v1\nkind: Pod\nmetadata: {{ name: p1 }}\nspec: {{ nodeName: {node} }}");

        var list = await ApiAssert.Success<ResourceListResponse<NodeSummary>>(await ws.Client.GetAsync(Url(ws, clusterId, "nodes"), Ct));

        var summary = Assert.Single(list.Items, n => n.Meta.Name == node);
        Assert.True(summary.Ready);
        Assert.Equal(["control-plane", "master"], summary.Roles);
        Assert.Equal(("10.0.0.4", 4000L, 8L * 1024 * 1024 * 1024, 110, 1), (summary.InternalIp, summary.CpuCapacityMillicores!.Value,
            summary.MemoryCapacityBytes!.Value, summary.PodCapacity!.Value, summary.PodCount));
    }

    [Fact]
    public async Task ListPods_StatusColumn_TerminatingEvictedUnknownAndFailedInit()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        void Pod(string name, string rest) =>
            api.Kube.Put($"/api/v1/namespaces/{ns}/pods/{name}", $"apiVersion: v1\nkind: Pod\nmetadata: {{ name: {name} }}\n{rest}");
        // A pod being deleted is Terminating whatever its phase.
        api.Kube.Put($"/api/v1/namespaces/{ns}/pods/leaving",
            "apiVersion: v1\nkind: Pod\nmetadata: { name: leaving, deletionTimestamp: \"2026-12-01T10:00:00Z\" }\nstatus: { phase: Running }");
        Pod("evicted", "status: { phase: Failed, reason: Evicted }");
        Pod("new", "spec: { containers: [{ name: app }] }");
        Pod("init-error", """
            spec: { initContainers: [{ name: migrate }, { name: seed }], containers: [{ name: app }] }
            status:
              phase: Pending
              initContainerStatuses:
                - { name: migrate, state: { terminated: { reason: Error, exitCode: 1 } } }
                - { name: seed, state: { waiting: { reason: PodInitializing } } }
            """);
        Pod("init-crash", """
            spec: { initContainers: [{ name: wait }], containers: [{ name: app }] }
            status: { phase: Pending, initContainerStatuses: [{ name: wait, state: { waiting: { reason: CrashLoopBackOff } } }] }
            """);

        var list = await ApiAssert.Success<ResourceListResponse<PodSummary>>(await ws.Client.GetAsync(Url(ws, clusterId, $"pods?namespace={ns}"), Ct));

        string Status(string name) => Assert.Single(list.Items, p => p.Meta.Name == name).Status;
        Assert.Equal(("Terminating", "Evicted", "Unknown"), (Status("leaving"), Status("evicted"), Status("new")));
        Assert.Equal(("Init:Error", "Init:CrashLoopBackOff"), (Status("init-error"), Status("init-crash")));
    }

    [Fact]
    public async Task ListEvents_LastSeenAndCount_FallBackInKubernetesOrder()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        void Event(string name, string rest) =>
            api.Kube.Put($"/api/v1/namespaces/{ns}/events/{name}",
                $"apiVersion: v1\nkind: Event\nmetadata: {{ name: {name}, creationTimestamp: \"2026-12-01T01:00:00Z\" }}\n{rest}");
        Event("classic", "type: Warning\nreason: BackOff\nmessage: restarting\ninvolvedObject: { kind: Pod, name: web-1 }\ncount: 3\n"
            + "lastTimestamp: \"2026-12-01T05:00:00Z\"\neventTime: \"2026-12-01T04:00:00Z\"");
        Event("micro", "eventTime: \"2026-12-01T04:00:00.123456Z\"");
        Event("series", "series: { count: 7, lastObservedTime: \"2026-12-01T03:00:00Z\" }");
        Event("bare", "reason: Created");

        var list = await ApiAssert.Success<ResourceListResponse<EventSummary>>(await ws.Client.GetAsync(Url(ws, clusterId, $"events?namespace={ns}"), Ct));

        EventSummary Named(string name) => Assert.Single(list.Items, e => e.Meta.Name == name);
        var classic = Named("classic");
        Assert.Equal(("Warning", "BackOff", "restarting", "Pod", "web-1", 3), (classic.Type, classic.Reason, classic.Message, classic.ObjectKind,
            classic.ObjectName, classic.Count));
        Assert.Equal(new DateTime(2026, 12, 1, 5, 0, 0, DateTimeKind.Utc), classic.LastSeenAt);
        Assert.Equal(new DateTime(2026, 12, 1, 4, 0, 0, DateTimeKind.Utc).AddTicks(1_234_560), Named("micro").LastSeenAt);
        Assert.Equal((7, new DateTime(2026, 12, 1, 3, 0, 0, DateTimeKind.Utc)), (Named("series").Count, Named("series").LastSeenAt!.Value));
        // Nothing but the object's own creation time; an event without any count happened once.
        Assert.Equal((1, new DateTime(2026, 12, 1, 1, 0, 0, DateTimeKind.Utc)), (Named("bare").Count, Named("bare").LastSeenAt!.Value));
    }

    [Fact]
    public async Task ListNodes_CordonedNode_WithUsage()
    {
        var (ws, clusterId) = await ClusterAsync();
        var node = "node-" + Guid.NewGuid().ToString("N")[..8];
        api.Kube.On("GET", "/api/v1/nodes", HttpStatusCode.OK, $$$"""
            {"kind":"NodeList","metadata":{},"items":[{"metadata":{"name":"{{{node}}}"},"spec":{"unschedulable":true},
              "status":{"conditions":[{"type":"Ready","status":"False"}]}}]}
            """);
        api.Kube.On("GET", "/apis/metrics.k8s.io/v1beta1/nodes", HttpStatusCode.OK, $$$"""
            {"items":[{"metadata":{"name":"{{{node}}}"},"usage":{"cpu":"1500m","memory":"2Gi"}}]}
            """);

        var list = await ApiAssert.Success<ResourceListResponse<NodeSummary>>(await ws.Client.GetAsync(Url(ws, clusterId, "nodes"), Ct));

        var summary = Assert.Single(list.Items, n => n.Meta.Name == node);
        Assert.Equal((false, true, 0), (summary.Ready, summary.Unschedulable, summary.PodCount));
        Assert.Empty(summary.Roles);
        Assert.Equal((1500L, 2L * 1024 * 1024 * 1024), (summary.CpuUsageMillicores!.Value, summary.MemoryUsageBytes!.Value));
        Assert.Null(summary.PodCapacity);
    }

    [Fact]
    public async Task ListConfigMaps_NullOrNumberValues_AndBinaryKeysByName()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        api.Kube.On("GET", $"/api/v1/namespaces/{ns}/configmaps", HttpStatusCode.OK, $$$"""
            {"kind":"ConfigMapList","metadata":{},"items":[{"metadata":{"name":"settings","namespace":"{{{ns}}}"},
              "data":{"empty":null,"port":8080,"mode":"fast"},"binaryData":{"logo.png":"iVBO","a.bin":"AA=="}}]}
            """);

        var list = await ApiAssert.Success<ResourceListResponse<ConfigMapSummary>>(
            await ws.Client.GetAsync(Url(ws, clusterId, $"configmaps?namespace={ns}"), Ct));

        var map = Assert.Single(list.Items);
        Assert.Equal(new Dictionary<string, string> { ["empty"] = "", ["port"] = "8080", ["mode"] = "fast" }, map.Data);
        Assert.Equal(["a.bin", "logo.png"], map.BinaryKeys);
    }

    [Fact]
    public async Task ListDeployments_ReadsReplicasImagesAndStrategy_DefaultsWhenMissing()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        api.Kube.Put($"/apis/apps/v1/namespaces/{ns}/deployments/web", """
            apiVersion: apps/v1
            kind: Deployment
            metadata: { name: web }
            spec:
              replicas: 3
              strategy: { type: RollingUpdate }
              template: { spec: { containers: [{ name: app, image: web:2 }, { name: proxy, image: envoy:1 }, { name: again, image: web:2 }] } }
            status: { readyReplicas: 2, updatedReplicas: 3, availableReplicas: 1 }
            """);
        api.Kube.Put($"/apis/apps/v1/namespaces/{ns}/deployments/bare", "apiVersion: apps/v1\nkind: Deployment\nmetadata: { name: bare }");

        var list = await ApiAssert.Success<ResourceListResponse<DeploymentSummary>>(
            await ws.Client.GetAsync(Url(ws, clusterId, $"deployments?namespace={ns}"), Ct));

        var web = Assert.Single(list.Items, d => d.Meta.Name == "web");
        Assert.Equal((3, 2, 3, 1, "RollingUpdate"), (web.Replicas, web.ReadyReplicas, web.UpdatedReplicas, web.AvailableReplicas, web.Strategy));
        Assert.Equal(["web:2", "envoy:1"], web.Images);
        // Kubernetes defaults spec.replicas to 1; nothing reported yet is 0.
        var bare = Assert.Single(list.Items, d => d.Meta.Name == "bare");
        Assert.Equal((1, 0, 0, 0, null), (bare.Replicas, bare.ReadyReplicas, bare.UpdatedReplicas, bare.AvailableReplicas, bare.Strategy));
        Assert.Empty(bare.Images);
    }

    [Fact]
    public async Task ListJobs_StatusFromConditionsThenSuspend_CountsAndTimes()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        void Job(string name, string body) =>
            api.Kube.Put($"/apis/batch/v1/namespaces/{ns}/jobs/{name}", $"apiVersion: batch/v1\nkind: Job\nmetadata: {{ name: {name} }}\n{body}");
        Job("done", """
            spec: { completions: 2 }
            status:
              succeeded: 2
              startTime: "2026-12-01T08:00:00Z"
              completionTime: "2026-12-01T08:05:00Z"
              conditions: [{ type: Complete, status: "True" }]
            """);
        Job("broken", """
            status: { failed: 4, conditions: [{ type: Complete, status: "False" }, { type: Failed, status: "True" }] }
            """);
        Job("paused", "spec: { suspend: true }");
        Job("busy", "status: { active: 1, startTime: \"2026-12-01T09:00:00Z\" }");

        var list = await ApiAssert.Success<ResourceListResponse<JobSummary>>(await ws.Client.GetAsync(Url(ws, clusterId, $"jobs?namespace={ns}"), Ct));

        JobSummary Named(string name) => Assert.Single(list.Items, j => j.Meta.Name == name);
        var done = Named("done");
        Assert.Equal(("Complete", 2, 2, 0, 0), (done.Status, done.Completions, done.Succeeded, done.Failed, done.Active));
        Assert.Equal((new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 1, 8, 5, 0, DateTimeKind.Utc)),
            (done.StartedAt, done.CompletedAt));
        Assert.Equal(("Failed", 4, (int?)null), (Named("broken").Status, Named("broken").Failed, Named("broken").Completions));
        Assert.Equal("Suspended", Named("paused").Status);
        var busy = Named("busy");
        Assert.Equal(("Running", 1, (DateTime?)null), (busy.Status, busy.Active, busy.CompletedAt));
    }

    [Fact]
    public async Task ListServices_ReadsPortsAndExternalAddresses()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        api.Kube.Put($"/api/v1/namespaces/{ns}/services/edge", """
            apiVersion: v1
            kind: Service
            metadata: { name: edge }
            spec:
              type: LoadBalancer
              clusterIP: 10.43.0.10
              externalIPs: [203.0.113.7]
              ports:
                - { name: http, port: 80, targetPort: web, protocol: TCP, nodePort: 30080 }
                - { port: 53, targetPort: 5353, protocol: UDP }
                - { port: 9000 }
            status: { loadBalancer: { ingress: [{ ip: 203.0.113.7 }, { hostname: lb.example.com }, { ip: 198.51.100.2 }] } }
            """);

        var list = await ApiAssert.Success<ResourceListResponse<ServiceSummary>>(await ws.Client.GetAsync(Url(ws, clusterId, $"services?namespace={ns}"), Ct));

        var service = Assert.Single(list.Items);
        Assert.Equal(("LoadBalancer", "10.43.0.10"), (service.Type, service.ClusterIp));
        // The same address from spec and status once; a target port is a name or a number; TCP when no protocol is given.
        Assert.Equal(["203.0.113.7", "lb.example.com", "198.51.100.2"], service.ExternalIps);
        Assert.Equal([
            new ServicePortSummary("http", 80, "web", "TCP", 30080),
            new ServicePortSummary(null, 53, "5353", "UDP", null),
            new ServicePortSummary(null, 9000, null, "TCP", null),
        ], service.Ports);
    }

    [Fact]
    public async Task ListIngresses_ReadsHostsTlsAndAddresses()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        api.Kube.Put($"/apis/networking.k8s.io/v1/namespaces/{ns}/ingresses/site", """
            apiVersion: networking.k8s.io/v1
            kind: Ingress
            metadata: { name: site }
            spec:
              ingressClassName: traefik
              tls: [{ hosts: [shop.example.com], secretName: shop-tls }]
              rules: [{ host: shop.example.com }, { host: api.example.com }, { host: shop.example.com }, { http: {} }]
            status: { loadBalancer: { ingress: [{ ip: 10.0.0.4 }, { hostname: edge.example.com }] } }
            """);
        api.Kube.Put($"/apis/networking.k8s.io/v1/namespaces/{ns}/ingresses/plain",
            "apiVersion: networking.k8s.io/v1\nkind: Ingress\nmetadata: { name: plain }\nspec: { tls: [] }");
        api.Kube.Put($"/apis/networking.k8s.io/v1/namespaces/{ns}/ingresses/bare", "apiVersion: networking.k8s.io/v1\nkind: Ingress\nmetadata: { name: bare }");

        var list = await ApiAssert.Success<ResourceListResponse<IngressSummary>>(await ws.Client.GetAsync(Url(ws, clusterId, $"ingresses?namespace={ns}"), Ct));

        var site = Assert.Single(list.Items, i => i.Meta.Name == "site");
        Assert.Equal(("traefik", true), (site.ClassName, site.Tls));
        Assert.Equal(["shop.example.com", "api.example.com"], site.Hosts);
        Assert.Equal(["10.0.0.4", "edge.example.com"], site.Addresses);
        // An empty tls list is no TLS.
        var plain = Assert.Single(list.Items, i => i.Meta.Name == "plain");
        Assert.Equal(((string?)null, false), (plain.ClassName, plain.Tls));
        Assert.Empty(plain.Hosts);
        Assert.Empty(plain.Addresses);
        Assert.False(Assert.Single(list.Items, i => i.Meta.Name == "bare").Tls);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task GetYaml_Secret_ReturnsBase64Data_IsAudited_AndEditable()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        api.Kube.Put($"/api/v1/namespaces/{ns}/secrets/db", "apiVersion: v1\nkind: Secret\nmetadata: { name: db, resourceVersion: \"3\" }\ndata: { password: aHVudGVyMg== }");

        var response = await ws.Client.GetAsync(Url(ws, clusterId, $"secrets/db/yaml?namespace={ns}"), Ct);
        var yaml = await ApiAssert.Success<ResourceYamlResponse>(response);

        Assert.False(yaml.ReadOnly);
        Assert.Contains("password: aHVudGVyMg==", yaml.Yaml, StringComparison.Ordinal);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var reveal = Assert.Single(await AuditAsync(ws.Id, $"Secret/{ns}/db"));
        Assert.Equal((AuditActions.SecretReveal, AuditCategory.ClusterResource, TimeOpsApiFactory.AdminEmail),
            (reveal.Action, reveal.Category, reveal.ActorName));
        Assert.Contains("password", reveal.Details, StringComparison.Ordinal);
        Assert.DoesNotContain("aHVudGVyMg", reveal.Details, StringComparison.Ordinal);

        var saved = await ApiAssert.Success<ResourceYamlResponse>(await ws.Client.PutAsJsonAsync(Url(ws, clusterId, $"secrets/db?namespace={ns}"),
            new ReplaceResourceRequest(yaml.Yaml.Replace("aHVudGVyMg==", "bmV3", StringComparison.Ordinal), "3"), TestJson.Options, Ct));
        Assert.Equal("bmV3", (string?)api.Kube.Objects[$"/api/v1/namespaces/{ns}/secrets/db"]["data"]!["password"]);
        Assert.Equal("4", saved.ResourceVersion);
        Assert.Contains(await AuditAsync(ws.Id, $"Secret/{ns}/db"), e => e.Action == AuditActions.ResourceUpdate);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task SecretDetail_KeysEventsAndStoreKeys_NoValues()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        api.Kube.Put($"/api/v1/namespaces/{ns}/secrets/db", """
            apiVersion: v1
            kind: Secret
            metadata: { name: db, uid: u-db, resourceVersion: "9", labels: { team: a }, annotations: { note: x } }
            type: Opaque
            data: { DB_PASSWORD: aHVudGVyMg==, TOKEN: YQ== }
            """);
        api.Kube.Put($"/api/v1/namespaces/{ns}/events/db.1", """
            apiVersion: v1
            kind: Event
            metadata: { name: db.1 }
            involvedObject: { kind: Secret, name: db, uid: u-db }
            type: Warning
            reason: Rotated
            message: rotated
            """);
        api.Kube.Put($"/api/v1/namespaces/{ns}/events/other.1", "apiVersion: v1\nkind: Event\nmetadata: { name: other.1 }\ninvolvedObject: { uid: u-other }");

        var response = await ws.Client.GetAsync(Url(ws, clusterId, $"secrets/db/detail?namespace={ns}"), Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        var detail = await ApiAssert.Success<ResourceDetailResponse>(response);

        Assert.DoesNotContain("aHVudGVyMg", body, StringComparison.Ordinal);
        Assert.Equal(("9", "a", "x"), (detail.ResourceVersion, detail.Labels["team"], detail.Annotations["note"]));
        Assert.Equal("Opaque", detail.Secret!.Type);
        Assert.Equal([new SecretKeySummary("DB_PASSWORD", 7), new SecretKeySummary("TOKEN", 1)], detail.Secret.Keys);
        Assert.Equal("Rotated", Assert.Single(detail.Events).Reason);
        Assert.Empty(detail.Secret.StoreKeys);
        Assert.Empty(await AuditAsync(ws.Id, $"Secret/{ns}/db"));   // the detail reveals nothing
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task SecretData_Reveal_ThenUpdate_AuditsKeyNamesOnly()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        var path = $"/api/v1/namespaces/{ns}/secrets/db";
        api.Kube.Put(path, "apiVersion: v1\nkind: Secret\nmetadata: { name: db, resourceVersion: \"5\" }\ndata: { DB_PASSWORD: cEBzcyJ3b3JkLTEyMw==, OLD: YQ==, BIN: //79 }");
        var url = Url(ws, clusterId, $"secrets/db/data?namespace={ns}");

        var revealResponse = await ws.Client.GetAsync(url, Ct);
        var revealed = await ApiAssert.Success<SecretDataResponse>(revealResponse);

        Assert.Equal("no-store", revealResponse.Headers.CacheControl?.ToString());
        Assert.Equal("5", revealed.ResourceVersion);
        Assert.Equal([new SecretValueResponse("BIN", null, 3, true), new SecretValueResponse("DB_PASSWORD", "p@ss\"word-123", 13, false),
            new SecretValueResponse("OLD", "a", 1, false)], revealed.Values);

        var updated = await ApiAssert.Success<SecretDataResponse>(await ws.Client.PatchAsJsonAsync(url,
            new UpdateSecretDataRequest("5", new Dictionary<string, string> { ["DB_PASSWORD"] = "n3w", ["API_KEY"] = "k" }, ["OLD"]), TestJson.Options, Ct));

        Assert.Equal("6", updated.ResourceVersion);
        var data = api.Kube.Objects[path]["data"]!.AsObject();
        Assert.Equal(("bjN3", "aw==", false), ((string?)data["DB_PASSWORD"], (string?)data["API_KEY"], data.ContainsKey("OLD")));
        Assert.Contains(api.Kube.Requests, r => r.Method == "PATCH" && r.PathAndQuery == $"{path}?fieldManager=timeops-ui");

        var events = await AuditAsync(ws.Id, $"Secret/{ns}/db");
        Assert.Equal([AuditActions.SecretReveal, AuditActions.SecretUpdate], events.Select(e => e.Action));
        Assert.All(events, e => Assert.Equal(clusterId, e.ClusterId));
        Assert.Contains("API_KEY", events[1].Details, StringComparison.Ordinal);
        Assert.DoesNotContain("n3w", string.Join(' ', events.Select(e => e.Details)), StringComparison.Ordinal);
        Assert.DoesNotContain(api.Logs.Entries, e => e.Contains("n3w", StringComparison.Ordinal) || e.Contains("word-123", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SecretData_Update_StaleVersion_IsConflict_InvalidRequest_IsBadRequest()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        api.Kube.Put($"/api/v1/namespaces/{ns}/secrets/db", "apiVersion: v1\nkind: Secret\nmetadata: { name: db, resourceVersion: \"5\" }\ndata: { A: YQ== }");
        var url = Url(ws, clusterId, $"secrets/db/data?namespace={ns}");

        await ApiAssert.Error(await ws.Client.PatchAsJsonAsync(url,
            new UpdateSecretDataRequest("4", new Dictionary<string, string> { ["A"] = "b" }, null), TestJson.Options, Ct),
            HttpStatusCode.Conflict, ClusterResourceErrors.Codes.Conflict);
        await ApiAssert.Error(await ws.Client.PatchAsJsonAsync(url,
            new UpdateSecretDataRequest("5", new Dictionary<string, string> { ["bad key"] = "b" }, null), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await ws.Client.PatchAsJsonAsync(url, new UpdateSecretDataRequest("5", null, null), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await ws.Client.GetAsync(Url(ws, clusterId, $"secrets/gone/data?namespace={ns}"), Ct),
            HttpStatusCode.NotFound, ClusterResourceErrors.Codes.NotFound);
        Assert.Empty(await AuditAsync(ws.Id, $"Secret/{ns}/db"));
    }

    [Fact]
    public async Task ConfigMapDetail_ReturnsValues_UpdateChangesKeys_AuditsKeyNamesOnly()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        var path = $"/api/v1/namespaces/{ns}/configmaps/app";
        api.Kube.Put(path, "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: app, resourceVersion: \"5\" }\ndata: { LOG_LEVEL: info, OLD: x }\nbinaryData: { logo: //79 }");

        var detail = await ApiAssert.Success<ResourceDetailResponse>(await ws.Client.GetAsync(Url(ws, clusterId, $"configmaps/app/detail?namespace={ns}"), Ct));

        Assert.Null(detail.Secret);
        Assert.Equal([new ConfigMapValueResponse("LOG_LEVEL", "info", 4, false), new ConfigMapValueResponse("OLD", "x", 1, false),
            new ConfigMapValueResponse("logo", null, 3, true)], detail.ConfigMap!.Values);

        var updated = await ApiAssert.Success<ConfigMapDataResponse>(await ws.Client.PatchAsJsonAsync(Url(ws, clusterId, $"configmaps/app/data?namespace={ns}"),
            new UpdateConfigMapDataRequest("5", new Dictionary<string, string> { ["LOG_LEVEL"] = "debug", ["NEW"] = "n" }, ["OLD", "logo"]), TestJson.Options, Ct));

        Assert.Equal("6", updated.ResourceVersion);
        Assert.Equal([new ConfigMapValueResponse("LOG_LEVEL", "debug", 5, false), new ConfigMapValueResponse("NEW", "n", 1, false)], updated.Values);
        Assert.False(api.Kube.Objects[path]["binaryData"]!.AsObject().ContainsKey("logo"));
        Assert.Contains(api.Kube.Requests, r => r.Method == "PATCH" && r.PathAndQuery == $"{path}?fieldManager=timeops-ui");

        var audit = Assert.Single(await AuditAsync(ws.Id, $"ConfigMap/{ns}/app"));
        Assert.Equal(AuditActions.ResourceUpdate, audit.Action);
        Assert.Contains("NEW", audit.Details, StringComparison.Ordinal);
        Assert.DoesNotContain("debug", audit.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfigMapData_Update_StaleVersion_IsConflict_InvalidRequest_IsBadRequest_Missing_IsNotFound()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        api.Kube.Put($"/api/v1/namespaces/{ns}/configmaps/app", "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: app, resourceVersion: \"5\" }\ndata: { A: a }");
        var url = Url(ws, clusterId, $"configmaps/app/data?namespace={ns}");

        await ApiAssert.Error(await ws.Client.PatchAsJsonAsync(url,
            new UpdateConfigMapDataRequest("4", new Dictionary<string, string> { ["A"] = "b" }, null), TestJson.Options, Ct),
            HttpStatusCode.Conflict, ClusterResourceErrors.Codes.Conflict);
        await ApiAssert.Error(await ws.Client.PatchAsJsonAsync(url,
            new UpdateConfigMapDataRequest("5", new Dictionary<string, string> { ["bad key"] = "b" }, null), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await ws.Client.PatchAsJsonAsync(url, new UpdateConfigMapDataRequest("5", null, null), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await ws.Client.PatchAsJsonAsync(Url(ws, clusterId, $"configmaps/gone/data?namespace={ns}"),
            new UpdateConfigMapDataRequest("5", new Dictionary<string, string> { ["A"] = "b" }, null), TestJson.Options, Ct),
            HttpStatusCode.NotFound, ClusterResourceErrors.Codes.NotFound);
        await ApiAssert.Error(await ws.Client.PatchAsJsonAsync(Url(ws, clusterId, "configmaps/app/data"),
            new UpdateConfigMapDataRequest("5", new Dictionary<string, string> { ["A"] = "b" }, null), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, ClusterResourceErrors.Codes.NamespaceRequired);
        Assert.Empty(await AuditAsync(ws.Id, $"ConfigMap/{ns}/app"));
    }

    [Fact]
    public async Task SecretDetail_ManagedSecretOfApp_ListsStoreKeys()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        Guid appId;
        using (var scope = api.Services.CreateScope())
        {
            var apps = scope.ServiceProvider.GetRequiredService<TimeOps.Domains.Repositories.IAppRepository>();
            var protector = scope.ServiceProvider.GetRequiredService<TimeOps.Application.Abstractions.ISecretProtector>();
            const string yaml = "apiVersion: v1\nkind: Secret\nmetadata: { name: creds }\nstringData: { URL: \"${{ secrets.DATABASE_URL }}\", PLAIN: x }";
            var (yamlCt, _) = TimeOps.Application.Features.Apps.AppSourceProtection.Protect(protector, ws.Id, yaml, null);
            var app = new App(ws.Id, clusterId, "web", ns, AppSourceType.Yaml, null, null, null, yamlCt, null, false, false,
                App.DefaultTimeoutSeconds, "t", DateTime.UtcNow);
            app.SetSecrets(["DATABASE_URL", "DB_PASSWORD"], "db", ["DB_PASSWORD"]);
            await apps.AddAsync(app, Ct);
            await apps.SaveChangesAsync(Ct);
            appId = app.Id;
        }
        api.Kube.Put($"/api/v1/namespaces/{ns}/secrets/db", $"apiVersion: v1\nkind: Secret\nmetadata: {{ name: db, labels: {{ timeops.io/app: \"{appId}\" }} }}\ndata: {{ DB_PASSWORD: YQ== }}");
        api.Kube.Put($"/api/v1/namespaces/{ns}/secrets/creds", $"apiVersion: v1\nkind: Secret\nmetadata: {{ name: creds, labels: {{ timeops.io/app: \"{appId}\" }} }}\ndata: {{ URL: YQ==, PLAIN: YQ== }}");

        var managed = await ApiAssert.Success<ResourceDetailResponse>(await ws.Client.GetAsync(Url(ws, clusterId, $"secrets/db/detail?namespace={ns}"), Ct));
        var fromYaml = await ApiAssert.Success<ResourceDetailResponse>(await ws.Client.GetAsync(Url(ws, clusterId, $"secrets/creds/detail?namespace={ns}"), Ct));

        Assert.Equal(("web", appId), (managed.AppName, managed.Meta.AppId));
        Assert.Equal([new SecretStoreKey("DB_PASSWORD", "DB_PASSWORD")], managed.Secret!.StoreKeys);
        Assert.Equal([new SecretStoreKey("URL", "DATABASE_URL")], fromYaml.Secret!.StoreKeys);
    }

    [Fact]
    public async Task Replace_ConfigMap_SavesAsUiManager_ThenStaleVersionIsConflict()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        api.Kube.Put($"/api/v1/namespaces/{ns}/configmaps/cfg", "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: cfg, resourceVersion: \"5\" }\ndata: { mode: slow }");
        var yaml = await ApiAssert.Success<ResourceYamlResponse>(await ws.Client.GetAsync(Url(ws, clusterId, $"configmaps/cfg/yaml?namespace={ns}"), Ct));
        Assert.False(yaml.ReadOnly);

        var saved = await ApiAssert.Success<ResourceYamlResponse>(await ws.Client.PutAsJsonAsync(Url(ws, clusterId, $"configmaps/cfg?namespace={ns}"),
            new ReplaceResourceRequest(yaml.Yaml.Replace("slow", "fast", StringComparison.Ordinal), yaml.ResourceVersion), TestJson.Options, Ct));

        Assert.Equal("6", saved.ResourceVersion);
        Assert.Equal("fast", (string?)api.Kube.Objects[$"/api/v1/namespaces/{ns}/configmaps/cfg"]["data"]!["mode"]);
        Assert.Contains(api.Kube.Requests, r => r.Method == "PUT" && r.PathAndQuery == $"/api/v1/namespaces/{ns}/configmaps/cfg?fieldManager=timeops-ui");
        await ApiAssert.Error(await ws.Client.PutAsJsonAsync(Url(ws, clusterId, $"configmaps/cfg?namespace={ns}"),
            new ReplaceResourceRequest(yaml.Yaml, yaml.ResourceVersion), TestJson.Options, Ct), HttpStatusCode.Conflict, ClusterResourceErrors.Codes.Conflict);
    }

    [Fact]
    public async Task Replace_RenamedOrInvalid_IsBadRequest()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        api.Kube.Put($"/api/v1/namespaces/{ns}/configmaps/cfg", "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: cfg, resourceVersion: \"1\" }");
        var url = Url(ws, clusterId, $"configmaps/cfg?namespace={ns}");

        var renamed = await ApiAssert.Error(await ws.Client.PutAsJsonAsync(url,
            new ReplaceResourceRequest("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: other }\n", "1"), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, ClusterResourceErrors.Codes.Invalid);
        Assert.Contains("metadata.name", renamed.Message, StringComparison.Ordinal);
        await ApiAssert.Error(await ws.Client.PutAsJsonAsync(url, new ReplaceResourceRequest("", ""), TestJson.Options, Ct),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await ws.Client.PutAsJsonAsync(Url(ws, clusterId, $"configmaps/missing?namespace={ns}"),
            new ReplaceResourceRequest("apiVersion: v1\nkind: ConfigMap\nmetadata: { name: missing }\n", "1"), TestJson.Options, Ct),
            HttpStatusCode.NotFound, ClusterResourceErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Delete_Pod_ThenMissing_AndReadOnlyKinds()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        api.Kube.Put($"/api/v1/namespaces/{ns}/pods/p", "apiVersion: v1\nkind: Pod\nmetadata: { name: p }");

        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(Url(ws, clusterId, $"pods/p?namespace={ns}"), Ct)).StatusCode);

        Assert.False(api.Kube.Objects.ContainsKey($"/api/v1/namespaces/{ns}/pods/p"));
        Assert.Equal(AuditActions.ResourceDelete, Assert.Single(await AuditAsync(ws.Id, $"Pod/{ns}/p")).Action);
        await ApiAssert.Error(await ws.Client.DeleteAsync(Url(ws, clusterId, $"pods/p?namespace={ns}"), Ct), HttpStatusCode.NotFound,
            ClusterResourceErrors.Codes.NotFound);
        await ApiAssert.Error(await ws.Client.DeleteAsync(Url(ws, clusterId, $"namespaces/{ns}"), Ct), HttpStatusCode.Forbidden,
            ClusterResourceErrors.Codes.ReadOnly);
        await ApiAssert.Error(await ws.Client.DeleteAsync(Url(ws, clusterId, "pods/p"), Ct), HttpStatusCode.BadRequest,
            ClusterResourceErrors.Codes.NamespaceRequired);
        await ApiAssert.Error(await ws.Client.DeleteAsync(Url(ws, clusterId, $"widgets/p?namespace={ns}"), Ct), HttpStatusCode.NotFound,
            ClusterResourceErrors.Codes.KindUnknown);
    }

    [Fact]
    public async Task ReplicaSet_YamlReadOnly_DeleteRefused()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        api.Kube.Put($"/apis/apps/v1/namespaces/{ns}/replicasets/web-586f", "apiVersion: apps/v1\nkind: ReplicaSet\nmetadata: { name: web-586f }");

        var yaml = await ApiAssert.Success<ResourceYamlResponse>(await ws.Client.GetAsync(Url(ws, clusterId, $"replicasets/web-586f/yaml?namespace={ns}"), Ct));

        Assert.True(yaml.ReadOnly);
        Assert.Contains("web-586f", yaml.Yaml, StringComparison.Ordinal);
        await ApiAssert.Error(await ws.Client.DeleteAsync(Url(ws, clusterId, $"replicasets/web-586f?namespace={ns}"), Ct), HttpStatusCode.Forbidden,
            ClusterResourceErrors.Codes.ReadOnly);
    }

    [Fact]
    public async Task Delete_WithUid_RecreatedObject_IsConflict_AndStays()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        var path = $"/api/v1/namespaces/{ns}/pods/db-0";
        // The StatefulSet recreated db-0 after the page listed it: same name, new uid.
        api.Kube.Put(path, "apiVersion: v1\nkind: Pod\nmetadata: { name: db-0, uid: new-uid }");

        await ApiAssert.Error(await ws.Client.DeleteAsync(Url(ws, clusterId, $"pods/db-0?namespace={ns}&uid=old-uid"), Ct),
            HttpStatusCode.Conflict, ClusterResourceErrors.Codes.Recreated);

        Assert.True(api.Kube.Objects.ContainsKey(path));
        Assert.Empty(await AuditAsync(ws.Id, $"Pod/{ns}/db-0"));

        Assert.Equal(HttpStatusCode.NoContent,
            (await ws.Client.DeleteAsync(Url(ws, clusterId, $"pods/db-0?namespace={ns}&uid=new-uid"), Ct)).StatusCode);
        Assert.False(api.Kube.Objects.ContainsKey(path));
        var deleted = Assert.Single(await AuditAsync(ws.Id, $"Pod/{ns}/db-0"));
        Assert.Contains("new-uid", deleted.Details, StringComparison.Ordinal);
    }

    private async Task<List<AuditEvent>> AuditAsync(Guid workspaceId, string targetKey)
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
        return await db.Set<AuditEvent>().AsNoTracking()
            .Where(e => e.WorkspaceId == workspaceId && e.TargetKey == targetKey)
            .OrderBy(e => e.OccurredAt).ThenBy(e => e.Id).ToListAsync(Ct);
    }

    [Fact]
    public async Task ScaleAndRestart_Deployment()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        var path = $"/apis/apps/v1/namespaces/{ns}/deployments/web";
        api.Kube.Put(path, "apiVersion: apps/v1\nkind: Deployment\nmetadata: { name: web }\nspec: { replicas: 1, template: { metadata: {} } }");

        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.PostAsJsonAsync(Url(ws, clusterId, $"deployments/web/scale?namespace={ns}"),
            new ScaleWorkloadRequest(3), TestJson.Options, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.PostAsync(Url(ws, clusterId, $"deployments/web/restart?namespace={ns}"), null, Ct)).StatusCode);

        var deployment = api.Kube.Objects[path];
        Assert.Equal(3, (int?)deployment["spec"]!["replicas"]);
        Assert.NotNull(deployment["spec"]!["template"]!["metadata"]!["annotations"]![WorkloadPatches.RestartedAtAnnotation]);
        Assert.Contains(api.Kube.Requests, r => r.Method == "PATCH" && r.PathAndQuery == $"{path}/scale?fieldManager=timeops-ui");
        var audit = await AuditAsync(ws.Id, $"Deployment/{ns}/web");
        Assert.Equal([AuditActions.WorkloadScale, AuditActions.WorkloadRestart], audit.Select(e => e.Action));
        Assert.Equal("{\"replicas\":3}", audit[0].Details);
    }

    [Fact]
    public async Task WorkloadActions_Errors()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();

        await ApiAssert.Error(await ws.Client.PostAsync(Url(ws, clusterId, $"configmaps/c/restart?namespace={ns}"), null, Ct),
            HttpStatusCode.BadRequest, ClusterResourceErrors.Codes.ActionUnsupported);
        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(Url(ws, clusterId, $"daemonsets/d/scale?namespace={ns}"), new ScaleWorkloadRequest(1),
            TestJson.Options, Ct), HttpStatusCode.BadRequest, ClusterResourceErrors.Codes.ActionUnsupported);
        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(Url(ws, clusterId, $"deployments/web/scale?namespace={ns}"),
            new ScaleWorkloadRequest(WorkloadPatches.MaxReplicas + 1), TestJson.Options, Ct), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await ws.Client.PostAsync(Url(ws, clusterId, $"deployments/gone/restart?namespace={ns}"), null, Ct),
            HttpStatusCode.NotFound, ClusterResourceErrors.Codes.NotFound);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Logs_ReturnsTail_NeverLogged()
    {
        var (ws, clusterId) = await ClusterAsync();
        var ns = Ns();
        const string line = "secret-looking log line 7f3a";
        api.Kube.On("GET", $"/api/v1/namespaces/{ns}/pods/web/log", _ => (HttpStatusCode.OK, line + "\n"));

        var logs = await ApiAssert.Success<PodLogResponse>(await ws.Client.GetAsync(
            Url(ws, clusterId, $"pods/web/logs?namespace={ns}&container=app&tailLines=50&timestamps=true"), Ct));

        Assert.Equal(line + "\n", logs.Text);
        Assert.Contains(api.Kube.Requests, r => r.PathAndQuery == $"/api/v1/namespaces/{ns}/pods/web/log?tailLines=50&limitBytes=1048576&container=app&timestamps=true");
        Assert.DoesNotContain(api.Logs.Entries, e => e.Contains(line, StringComparison.Ordinal));
        await ApiAssert.Error(await ws.Client.GetAsync(Url(ws, clusterId, $"pods/gone/logs?namespace={ns}"), Ct), HttpStatusCode.NotFound,
            ClusterResourceErrors.Codes.NotFound);
        await ApiAssert.Error(await ws.Client.GetAsync(Url(ws, clusterId, $"pods/web/logs?namespace={ns}&tailLines=0"), Ct), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task UnknownCluster_IsNotFound_UnreachableApi_IsBadGateway()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var unreachable = await ClusterRequests.ImportAsync(ws, "down", $"https://{ClusterApiFactory.UnreachableApiPrefix}.example:6443");

        await ApiAssert.Error(await ws.Client.GetAsync(Url(ws, Guid.NewGuid(), "pods"), Ct), HttpStatusCode.NotFound, ClusterErrors.Codes.NotFound);
        await ApiAssert.Error(await ws.Client.GetAsync(Url(ws, unreachable.Id, "pods"), Ct), HttpStatusCode.BadGateway, ClusterErrors.Codes.Unreachable);
    }

    [Fact]
    public async Task ServerCluster_ListsDirectly_WithoutTunnel()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);
        var host = cluster.Nodes[0].ServerHost!;

        await ApiAssert.Success<ResourceListResponse<NamespaceSummary>>(await ws.Client.GetAsync(Url(ws, cluster.Id, "namespaces"), Ct));
        await ApiAssert.Success<ResourceListResponse<NamespaceSummary>>(await ws.Client.GetAsync(Url(ws, cluster.Id, "namespaces"), Ct));

        Assert.Single(api.Ssh.KubeconfigReads, h => h == host);
        Assert.DoesNotContain(api.Ssh.Forwards, f => f.Host == host);
    }
}
