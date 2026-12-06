output "namespace" {
  value = kubernetes_namespace_v1.this.metadata[0].name
}

output "ui_url" {
  description = "Address of the UI (point your DNS CNAME at the host when ui_domain is set)."
  value       = try("${var.acm_certificate_arn == null ? "http" : "https"}://${coalesce(var.ui_domain, kubernetes_ingress_v1.web_ui.status[0].load_balancer[0].ingress[0].hostname)}", "pending")
}

output "ui_load_balancer_hostname" {
  value = try(kubernetes_ingress_v1.web_ui.status[0].load_balancer[0].ingress[0].hostname, "pending")
}

output "kibana_url" {
  value = local.kibana_public_url == "" ? "not exposed (kubectl -n ${var.namespace} port-forward svc/kibana 5601:5601)" : local.kibana_public_url
}
