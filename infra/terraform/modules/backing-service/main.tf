terraform {
  required_version = ">= 1.10"
  required_providers {
    kubernetes = {
      source  = "hashicorp/kubernetes"
      version = "~> 2.38"
    }
  }
}

# A single-instance data store (MongoDB, Redis, PostgreSQL, SQL Server, RabbitMQ, Elasticsearch):
# StatefulSet with an EBS-backed volume + ClusterIP Service.
#
# This mirrors docker-compose so the same service configuration works everywhere. For production data
# consider managed services (DocumentDB, ElastiCache, RDS, Amazon MQ, OpenSearch) and point the
# connection strings of the services at them instead.

locals {
  labels = {
    "app.kubernetes.io/name"       = var.name
    "app.kubernetes.io/part-of"    = "shopping"
    "app.kubernetes.io/component"  = "datastore"
    "app.kubernetes.io/managed-by" = "terraform"
  }
  selector   = { "app.kubernetes.io/name" = var.name }
  has_secret = length(var.secret_env) > 0
  has_volume = var.storage_size != null
}

resource "kubernetes_secret_v1" "env" {
  count = local.has_secret ? 1 : 0

  metadata {
    name      = "${var.name}-env"
    namespace = var.namespace
    labels    = local.labels
  }
  data = var.secret_env
}

resource "kubernetes_stateful_set_v1" "this" {
  metadata {
    name      = var.name
    namespace = var.namespace
    labels    = local.labels
  }

  spec {
    service_name = var.name
    replicas     = 1

    selector {
      match_labels = local.selector
    }

    update_strategy {
      type = "RollingUpdate"
    }

    template {
      metadata {
        labels = merge(local.labels, local.selector)
      }

      spec {
        termination_grace_period_seconds = 60

        security_context {
          run_as_user     = var.run_as_user
          run_as_group    = var.fs_group
          fs_group        = var.fs_group
          run_as_non_root = var.run_as_user != 0
        }

        container {
          name  = var.name
          image = var.image
          args  = var.args

          dynamic "port" {
            for_each = var.ports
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
                name = "${var.name}-env"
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

          dynamic "volume_mount" {
            for_each = local.has_volume ? [1] : []
            content {
              name       = "data"
              mount_path = var.mount_path
              # EBS volumes contain lost+found, which several databases refuse to start with
              sub_path = "data"
            }
          }

          startup_probe {
            exec {
              command = var.probe_command
            }
            period_seconds    = 10
            failure_threshold = 30
            timeout_seconds   = 10
          }

          readiness_probe {
            exec {
              command = var.probe_command
            }
            period_seconds  = 10
            timeout_seconds = 10
          }

          liveness_probe {
            exec {
              command = var.probe_command
            }
            period_seconds    = 30
            timeout_seconds   = 10
            failure_threshold = 6
          }
        }
      }
    }

    dynamic "volume_claim_template" {
      for_each = local.has_volume ? [1] : []
      content {
        metadata {
          name = "data"
        }
        spec {
          access_modes       = ["ReadWriteOnce"]
          storage_class_name = var.storage_class
          resources {
            requests = { storage = var.storage_size }
          }
        }
      }
    }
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
      for_each = var.ports
      content {
        name        = port.key
        port        = port.value
        target_port = port.key
      }
    }
  }
}
