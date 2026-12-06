terraform {
  required_version = ">= 1.10"
  required_providers {
    kubernetes = {
      source  = "hashicorp/kubernetes"
      version = "~> 2.38"
    }
  }
}

# A stateless workload: Deployment + ClusterIP Service (+ optional HPA and Secret).
# Used for every .NET service, the Next.js UI and Kibana.

locals {
  labels = merge({
    "app.kubernetes.io/name"       = var.name
    "app.kubernetes.io/part-of"    = "shopping"
    "app.kubernetes.io/managed-by" = "terraform"
  }, var.labels)

  selector    = { "app.kubernetes.io/name" = var.name }
  probe_port  = coalesce(var.probe_port, var.port)
  has_secret  = length(var.secret_env) > 0
  all_ports   = merge({ http = var.port }, var.extra_ports)
  autoscale   = var.autoscaling.enabled
  secret_name = "${var.name}-env"
  config_hash = sha1(jsonencode([var.env, nonsensitive(sha1(jsonencode(var.secret_env)))]))
}

resource "kubernetes_secret_v1" "env" {
  count = local.has_secret ? 1 : 0

  metadata {
    name      = local.secret_name
    namespace = var.namespace
    labels    = local.labels
  }
  data = var.secret_env
}

resource "kubernetes_deployment_v1" "this" {
  metadata {
    name      = var.name
    namespace = var.namespace
    labels    = local.labels
  }

  spec {
    replicas = var.replicas

    selector {
      match_labels = local.selector
    }

    strategy {
      type = "RollingUpdate"
      rolling_update {
        max_surge       = "25%"
        max_unavailable = "0"
      }
    }

    template {
      metadata {
        labels = merge(local.labels, local.selector)
        annotations = {
          # roll the pods when configuration changes
          "checksum/config" = local.config_hash
        }
      }

      spec {
        termination_grace_period_seconds = 30

        dynamic "image_pull_secrets" {
          for_each = var.image_pull_secret == null ? [] : [var.image_pull_secret]
          content {
            name = image_pull_secrets.value
          }
        }

        security_context {
          run_as_non_root = true
          run_as_user     = var.run_as_user
          seccomp_profile {
            type = "RuntimeDefault"
          }
        }

        container {
          name              = var.name
          image             = var.image
          image_pull_policy = "IfNotPresent"
          args              = var.args

          dynamic "port" {
            for_each = local.all_ports
            content {
              name           = port.key
              container_port = port.value
            }
          }

          dynamic "env" {
            for_each = var.env
            content {
              name  = env.key
              value = env.value
            }
          }

          dynamic "env_from" {
            for_each = local.has_secret ? [1] : []
            content {
              secret_ref {
                name = local.secret_name
              }
            }
          }

          resources {
            requests = var.resources.requests
            limits   = var.resources.limits
          }

          security_context {
            allow_privilege_escalation = false
            capabilities {
              drop = ["ALL"]
            }
          }

          startup_probe {
            http_get {
              path = var.readiness_path
              port = local.probe_port
            }
            period_seconds    = 5
            failure_threshold = 36 # up to 3 minutes: database migrations run on first start
          }

          readiness_probe {
            http_get {
              path = var.readiness_path
              port = local.probe_port
            }
            period_seconds    = 10
            timeout_seconds   = 5
            failure_threshold = 3
          }

          liveness_probe {
            http_get {
              path = var.liveness_path
              port = local.probe_port
            }
            period_seconds    = 15
            timeout_seconds   = 5
            failure_threshold = 3
          }
        }
      }
    }
  }

  lifecycle {
    # the HPA owns the replica count when autoscaling is on
    ignore_changes = [spec[0].replicas]
  }

  depends_on = [kubernetes_secret_v1.env]
}

resource "kubernetes_service_v1" "this" {
  metadata {
    name      = var.name
    namespace = var.namespace
    labels    = local.labels
  }

  spec {
    type     = "ClusterIP"
    selector = local.selector

    dynamic "port" {
      for_each = local.all_ports
      content {
        name        = port.key
        port        = port.value
        target_port = port.key
        # h2c lets meshes / ALB treat the gRPC port correctly
        app_protocol = port.key == "grpc" ? "kubernetes.io/h2c" : null
      }
    }
  }
}

resource "kubernetes_horizontal_pod_autoscaler_v2" "this" {
  count = local.autoscale ? 1 : 0

  metadata {
    name      = var.name
    namespace = var.namespace
    labels    = local.labels
  }

  spec {
    min_replicas = var.autoscaling.min_replicas
    max_replicas = var.autoscaling.max_replicas

    scale_target_ref {
      api_version = "apps/v1"
      kind        = "Deployment"
      name        = kubernetes_deployment_v1.this.metadata[0].name
    }

    metric {
      type = "Resource"
      resource {
        name = "cpu"
        target {
          type                = "Utilization"
          average_utilization = var.autoscaling.cpu_percent
        }
      }
    }
  }
}

resource "kubernetes_pod_disruption_budget_v1" "this" {
  count = var.replicas > 1 || (local.autoscale && var.autoscaling.min_replicas > 1) ? 1 : 0

  metadata {
    name      = var.name
    namespace = var.namespace
    labels    = local.labels
  }

  spec {
    max_unavailable = "1"
    selector {
      match_labels = local.selector
    }
  }
}
