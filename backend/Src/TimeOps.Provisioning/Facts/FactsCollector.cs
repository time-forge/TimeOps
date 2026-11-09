using TimeOps.Provisioning.Ssh;

namespace TimeOps.Provisioning.Facts;

/// <summary>Reads <see cref="MachineFacts"/> with one read-only script (no sudo, nothing installed).</summary>
public static class FactsCollector
{
    /// <summary>POSIX sh; every line is "key=value". Tools that are missing print an empty value.</summary>
    public const string Script = """
        LC_ALL=C; export LC_ALL
        echo "uname_s=$(uname -s)"
        echo "uname_m=$(uname -m)"
        echo "kernel=$(uname -r)"
        echo "hostname=$(hostname 2>/dev/null || cat /etc/hostname 2>/dev/null)"
        if [ -r /etc/os-release ]; then
          . /etc/os-release
          echo "os_id=${ID:-}"; echo "os_name=${NAME:-}"; echo "os_version=${VERSION_ID:-}"
        fi
        model=$(grep -m1 -i 'model name' /proc/cpuinfo 2>/dev/null | cut -d: -f2-)
        [ -z "$model" ] && model=$(lscpu 2>/dev/null | sed -n 's/^Model name: *//p' | head -n1)
        echo "cpu_model=$model"
        echo "cpu_cores=$(nproc 2>/dev/null || grep -c ^processor /proc/cpuinfo)"
        echo "mem_total_kb=$(awk '/^MemTotal:/{print $2}' /proc/meminfo 2>/dev/null)"
        echo "disk_total_kb=$(df -Pk / 2>/dev/null | awk 'NR==2{print $2}')"
        echo "k3s=$(k3s --version 2>/dev/null | head -n1)"
        echo "docker=$(docker --version 2>/dev/null)"
        for d in /sys/block/*; do
          n=${d##*/}
          case $n in loop*|ram*|zram*|dm-*|sr*|md*|fd*|nbd*) continue;; esac
          [ -r "$d/size" ] || continue
          echo "disk=$n|$(( $(cat "$d/size") * 512 ))|$(cat "$d/queue/rotational" 2>/dev/null)|$(cat "$d/device/model" 2>/dev/null | tr -s ' ')"
          for p in "$d/$n"*; do
            [ -e "$p/partition" ] && echo "part=$n|${p##*/}|$(( $(cat "$p/size") * 512 ))"
          done
        done
        awk '$1 ~ "^/dev/" {print "mount=" $1 "|" $2 "|" $3}' /proc/mounts 2>/dev/null
        """;

    public static async Task<MachineFacts> GatherAsync(IRemoteShell shell, TimeSpan timeout, CancellationToken ct)
    {
        var result = await shell.RunAsync(RemoteScript.Command(Script), timeout, ct);
        return FactsParser.Parse(result.StdOut);
    }
}
