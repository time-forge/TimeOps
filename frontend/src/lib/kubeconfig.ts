/** The command that prints a k3s server's kubeconfig (what users paste into a Kubernetes tool). */
export const K3S_KUBECONFIG_COMMAND = "sudo cat /etc/rancher/k3s/k3s.yaml"
export const API_SERVER_PLACEHOLDER = "https://<server-ip>:6443"
export const KUBECONFIG_MAX = 32000
export const CONTEXT_MAX = 253
export const API_SERVER_MAX = 500

const LOOPBACK_SERVER = /server:\s*["']?https?:\/\/(127\.\d+\.\d+\.\d+|localhost|\[::1\])[:/\s"']/i

/** The pasted kubeconfig points at 127.0.0.1 / localhost (k3s always does): the API address is needed. */
export const hasLoopbackServer = (kubeconfig: string) => LOOPBACK_SERVER.test(kubeconfig)
