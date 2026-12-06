locals {
  registry_prefix = "docker.io/${var.docker_registry}"

  # service (k8s name = host name used by ocelot.json / the aggregator) -> image repository created by ../bootstrap
  images = {
    catalog-api         = "shopping-catalog-api"
    basket-api          = "shopping-basket-api"
    discount-api        = "shopping-discount-api"
    discount-grpc       = "shopping-discount-grpc"
    ordering-api        = "shopping-ordering-api"
    shopping-aggregator = "shopping-aggregator"
    ocelot-gateway      = "shopping-gateway"
    web-ui              = "shopping-web-ui"
  }
  image = { for svc, repo in local.images : svc => "${local.registry_prefix}/${repo}:${var.image_tag}" }

  pull_secret = var.dockerhub_username != null && var.dockerhub_token != null ? "dockerhub-pull" : null

  # environment shared by every .NET service
  dotnet_env = {
    ASPNETCORE_ENVIRONMENT      = var.aspnetcore_environment
    ASPNETCORE_HTTP_PORTS       = "8080"
    ElasticConfiguration__Uri   = "http://elasticsearch:9200"
    LoggingOptions__JsonConsole = "true" # one JSON line per event on stdout: `kubectl logs` stays machine readable
  }

  discount_connection = "Server=discountdb;Port=5432;Database=DiscountDb;User Id=${var.postgres_user};Password=${var.postgres_password};"
  rabbitmq_url        = "amqp://${var.rabbitmq_user}:${urlencode(var.rabbitmq_password)}@rabbitmq:5672"

  kibana_hostname   = var.expose_kibana ? try(kubernetes_ingress_v1.kibana[0].status[0].load_balancer[0].ingress[0].hostname, "") : ""
  kibana_public_url = var.kibana_public_url != "" ? var.kibana_public_url : (local.kibana_hostname != "" ? "${var.acm_certificate_arn != null ? "https" : "http"}://${local.kibana_hostname}" : "")

  dotnet_resources = {
    requests = { cpu = "100m", memory = "192Mi" }
    limits   = { memory = "512Mi" }
  }
  autoscaling = {
    enabled      = true
    min_replicas = var.replicas
    max_replicas = var.replicas * 2
  }
}

resource "kubernetes_namespace_v1" "this" {
  metadata {
    name = var.namespace
    labels = {
      "app.kubernetes.io/part-of"          = "shopping"
      "pod-security.kubernetes.io/enforce" = "baseline"
      "pod-security.kubernetes.io/warn"    = "restricted"
    }
  }
}

resource "kubernetes_secret_v1" "dockerhub_pull" {
  count = local.pull_secret == null ? 0 : 1

  metadata {
    name      = local.pull_secret
    namespace = kubernetes_namespace_v1.this.metadata[0].name
  }
  type = "kubernetes.io/dockerconfigjson"
  data = {
    ".dockerconfigjson" = jsonencode({
      auths = {
        "https://index.docker.io/v1/" = {
          username = var.dockerhub_username
          password = var.dockerhub_token
          auth     = base64encode("${var.dockerhub_username}:${var.dockerhub_token}")
        }
      }
    })
  }
}

# ===================================================================== data stores

module "catalogdb" {
  source        = "../modules/backing-service"
  name          = "catalogdb"
  namespace     = kubernetes_namespace_v1.this.metadata[0].name
  image         = "mongo:8"
  ports         = { mongo = 27017 }
  mount_path    = "/data/db"
  storage_size  = var.storage_sizes.mongo
  run_as_user   = 999
  fs_group      = 999
  probe_command = ["mongosh", "--quiet", "--eval", "db.adminCommand('ping').ok"]
}

module "basketdb" {
  source        = "../modules/backing-service"
  name          = "basketdb"
  namespace     = kubernetes_namespace_v1.this.metadata[0].name
  image         = "redis:7-alpine"
  ports         = { redis = 6379 }
  run_as_user   = 999
  fs_group      = 999
  probe_command = ["redis-cli", "ping"]
  resources = {
    requests = { cpu = "50m", memory = "64Mi" }
    limits   = { memory = "256Mi" }
  }
}

module "discountdb" {
  source       = "../modules/backing-service"
  name         = "discountdb"
  namespace    = kubernetes_namespace_v1.this.metadata[0].name
  image        = "postgres:17"
  ports        = { postgres = 5432 }
  mount_path   = "/var/lib/postgresql/data"
  storage_size = var.storage_sizes.postgres
  run_as_user  = 999
  fs_group     = 999
  env = {
    POSTGRES_USER = var.postgres_user
    POSTGRES_DB   = "DiscountDb"
  }
  secret_env    = { POSTGRES_PASSWORD = var.postgres_password }
  probe_command = ["sh", "-c", "pg_isready -U \"$POSTGRES_USER\" -d \"$POSTGRES_DB\""]
}

module "orderdb" {
  source       = "../modules/backing-service"
  name         = "orderdb"
  namespace    = kubernetes_namespace_v1.this.metadata[0].name
  image        = "mcr.microsoft.com/mssql/server:2022-latest"
  ports        = { sql = 1433 }
  mount_path   = "/var/opt/mssql"
  storage_size = var.storage_sizes.mssql
  run_as_user  = 10001 # "mssql" user of the image
  fs_group     = 10001
  env = {
    ACCEPT_EULA = "Y"
  }
  secret_env = { MSSQL_SA_PASSWORD = var.mssql_sa_password }
  probe_command = [
    "sh", "-c",
    "/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P \"$MSSQL_SA_PASSWORD\" -Q 'SELECT 1' -b -o /dev/null",
  ]
  resources = {
    requests = { cpu = "250m", memory = "2Gi" } # SQL Server refuses to start with less than 2 GB
    limits   = { memory = "3Gi" }
  }
}

module "rabbitmq" {
  source       = "../modules/backing-service"
  name         = "rabbitmq"
  namespace    = kubernetes_namespace_v1.this.metadata[0].name
  image        = "rabbitmq:4-management-alpine"
  ports        = { amqp = 5672, management = 15672 }
  mount_path   = "/var/lib/rabbitmq"
  storage_size = var.storage_sizes.rabbitmq
  run_as_user  = 100 # "rabbitmq" user / group of the alpine image
  fs_group     = 101
  env = {
    RABBITMQ_DEFAULT_USER = var.rabbitmq_user
  }
  secret_env    = { RABBITMQ_DEFAULT_PASS = var.rabbitmq_password }
  probe_command = ["rabbitmq-diagnostics", "-q", "ping"]
}

module "elasticsearch" {
  source       = "../modules/backing-service"
  name         = "elasticsearch"
  namespace    = kubernetes_namespace_v1.this.metadata[0].name
  image        = "docker.elastic.co/elasticsearch/elasticsearch:8.17.0"
  ports        = { http = 9200 }
  mount_path   = "/usr/share/elasticsearch/data"
  storage_size = var.storage_sizes.elasticsearch
  run_as_user  = 1000
  fs_group     = 1000
  env = {
    "discovery.type"         = "single-node"
    "xpack.security.enabled" = "false" # reachable only inside the cluster
    "node.store.allow_mmap"  = "false" # avoids the privileged vm.max_map_count init container
    ES_JAVA_OPTS             = "-Xms1g -Xmx1g"
  }
  probe_command = ["sh", "-c", "curl -s http://localhost:9200/_cluster/health | grep -Eq '\"status\":\"(green|yellow)\"'"]
  resources = {
    requests = { cpu = "250m", memory = "2Gi" }
    limits   = { memory = "2Gi" }
  }
}

# Index template for the application logs: 1 shard / 0 replicas, ids as keyword. The services wait for this job so
# the very first daily index already uses it (Terraform waits for completion).
resource "kubernetes_job_v1" "elasticsearch_init" {
  metadata {
    name      = "elasticsearch-init"
    namespace = kubernetes_namespace_v1.this.metadata[0].name
  }

  spec {
    backoff_limit = 10

    template {
      metadata {
        labels = { "app.kubernetes.io/name" = "elasticsearch-init" }
      }
      spec {
        restart_policy = "OnFailure"

        security_context {
          run_as_non_root = true
          run_as_user     = 100 # curl_user of the image
        }

        container {
          name    = "init"
          image   = "curlimages/curl:8.11.1"
          command = ["/bin/sh", "-c"]
          args = [<<-EOT
            until curl -sf http://elasticsearch:9200/_cluster/health >/dev/null; do echo waiting for elasticsearch; sleep 5; done
            curl -sf -X PUT http://elasticsearch:9200/_index_template/applogs \
              -H 'Content-Type: application/json' \
              -d '{"index_patterns":["applogs-*"],"priority":200,"template":{"settings":{"number_of_shards":1,"number_of_replicas":0},"mappings":{"properties":{"CorrelationId":{"type":"keyword"},"Application":{"type":"keyword"},"Environment":{"type":"keyword"},"level":{"type":"keyword"},"SourceContext":{"type":"keyword"},"RequestPath":{"type":"keyword"}}}}}'
          EOT
          ]
          security_context {
            allow_privilege_escalation = false
            capabilities {
              drop = ["ALL"]
            }
          }
        }
      }
    }
  }

  wait_for_completion = true
  timeouts {
    create = "15m"
  }
  depends_on = [module.elasticsearch]
}
module "kibana" {
  source            = "../modules/microservice"
  name              = "kibana"
  namespace         = kubernetes_namespace_v1.this.metadata[0].name
  image             = "docker.elastic.co/kibana/kibana:8.17.0"
  replicas          = 1
  port              = 5601
  readiness_path    = "/api/status"
  liveness_path     = "/api/status"
  run_as_user       = 1000
  image_pull_secret = null
  env = {
    ELASTICSEARCH_HOSTS = "http://elasticsearch:9200"
  }
  resources = {
    requests = { cpu = "200m", memory = "768Mi" }
    limits   = { memory = "1Gi" }
  }
  depends_on = [module.elasticsearch]
}

# Creates the "applogs-*" data view so Kibana Discover works from the first minute.
resource "kubernetes_job_v1" "kibana_setup" {
  metadata {
    name      = "kibana-setup"
    namespace = kubernetes_namespace_v1.this.metadata[0].name
  }

  spec {
    backoff_limit = 10

    template {
      metadata {
        labels = { "app.kubernetes.io/name" = "kibana-setup" }
      }
      spec {
        restart_policy = "OnFailure"

        security_context {
          run_as_non_root = true
          run_as_user     = 100 # curl_user of the image
        }

        container {
          name    = "setup"
          image   = "curlimages/curl:8.11.1"
          command = ["/bin/sh", "-c"]
          args = [<<-EOT
            until curl -sf http://kibana:5601/api/status >/dev/null; do echo waiting for kibana; sleep 5; done
            curl -sf -X POST http://kibana:5601/api/data_views/data_view \
              -H 'kbn-xsrf: true' -H 'Content-Type: application/json' \
              -d '{"override":true,"data_view":{"id":"applogs","title":"applogs-*","name":"Application logs","timeFieldName":"@timestamp"}}'
          EOT
          ]
          security_context {
            allow_privilege_escalation = false
            capabilities {
              drop = ["ALL"]
            }
          }
        }
      }
    }
  }

  wait_for_completion = false
  depends_on          = [module.kibana]
}

# ===================================================================== services

module "catalog_api" {
  source            = "../modules/microservice"
  name              = "catalog-api"
  namespace         = kubernetes_namespace_v1.this.metadata[0].name
  image             = local.image["catalog-api"]
  replicas          = var.replicas
  autoscaling       = local.autoscaling
  resources         = local.dotnet_resources
  image_pull_secret = local.pull_secret
  env = merge(local.dotnet_env, {
    DatabaseSettings__ConnectionString = "mongodb://catalogdb:27017"
  })
  depends_on = [module.catalogdb, kubernetes_job_v1.elasticsearch_init]
}

module "discount_api" {
  source            = "../modules/microservice"
  name              = "discount-api"
  namespace         = kubernetes_namespace_v1.this.metadata[0].name
  image             = local.image["discount-api"]
  replicas          = var.replicas
  autoscaling       = local.autoscaling
  resources         = local.dotnet_resources
  image_pull_secret = local.pull_secret
  env               = local.dotnet_env
  secret_env        = { DatabaseSettings__ConnectionString = local.discount_connection }
  depends_on        = [module.discountdb, kubernetes_job_v1.elasticsearch_init]
}

module "discount_grpc" {
  source            = "../modules/microservice"
  name              = "discount-grpc"
  namespace         = kubernetes_namespace_v1.this.metadata[0].name
  image             = local.image["discount-grpc"]
  replicas          = var.replicas
  autoscaling       = local.autoscaling
  resources         = local.dotnet_resources
  image_pull_secret = local.pull_secret
  # 8080 = gRPC (HTTP/2 only, named "grpc" -> h2c), 8081 = health probes (HTTP/1.1)
  port        = 8080
  extra_ports = { health = 8081 }
  probe_port  = 8081
  env = merge(local.dotnet_env, {
    Kestrel__Endpoints__Grpc__Url   = "http://*:8080"
    Kestrel__Endpoints__Health__Url = "http://*:8081"
  })
  secret_env = { DatabaseSettings__ConnectionString = local.discount_connection }
  depends_on = [module.discountdb, kubernetes_job_v1.elasticsearch_init]
}

module "basket_api" {
  source            = "../modules/microservice"
  name              = "basket-api"
  namespace         = kubernetes_namespace_v1.this.metadata[0].name
  image             = local.image["basket-api"]
  replicas          = var.replicas
  autoscaling       = local.autoscaling
  resources         = local.dotnet_resources
  image_pull_secret = local.pull_secret
  env = merge(local.dotnet_env, {
    CacheSettings__ConnectionString = "basketdb:6379"
    GrpcSettings__DiscountUrl       = "http://discount-grpc:8080"
  })
  secret_env = { EventBusSettings__HostAddress = local.rabbitmq_url }
  depends_on = [module.basketdb, module.rabbitmq, module.discount_grpc, kubernetes_job_v1.elasticsearch_init]
}

module "ordering_api" {
  source            = "../modules/microservice"
  name              = "ordering-api"
  namespace         = kubernetes_namespace_v1.this.metadata[0].name
  image             = local.image["ordering-api"]
  replicas          = var.replicas
  autoscaling       = local.autoscaling
  resources         = local.dotnet_resources
  image_pull_secret = local.pull_secret
  env               = local.dotnet_env
  secret_env = {
    ConnectionStrings__OrderingConnectionString = "Server=orderdb;Database=OrderDb;User Id=sa;Password=${var.mssql_sa_password};TrustServerCertificate=True"
    EventBusSettings__HostAddress               = local.rabbitmq_url
    EmailSettings__ApiKey                       = var.sendgrid_api_key
  }
  depends_on = [module.orderdb, module.rabbitmq, kubernetes_job_v1.elasticsearch_init]
}

module "shopping_aggregator" {
  source            = "../modules/microservice"
  name              = "shopping-aggregator"
  namespace         = kubernetes_namespace_v1.this.metadata[0].name
  image             = local.image["shopping-aggregator"]
  replicas          = var.replicas
  autoscaling       = local.autoscaling
  resources         = local.dotnet_resources
  image_pull_secret = local.pull_secret
  env = merge(local.dotnet_env, {
    ApiSettings__CatalogUrl            = "http://catalog-api:8080"
    ApiSettings__BasketUrl             = "http://basket-api:8080"
    ApiSettings__OrderingUrl           = "http://ordering-api:8080"
    ApiSettings__DiscountUrl           = "http://discount-api:8080"
    ApiSettings__DiscountGrpcHealthUrl = "http://discount-grpc:8081"
  })
  depends_on = [module.catalog_api, module.basket_api, module.ordering_api]
}

module "ocelot_gateway" {
  source            = "../modules/microservice"
  name              = "ocelot-gateway"
  namespace         = kubernetes_namespace_v1.this.metadata[0].name
  image             = local.image["ocelot-gateway"]
  replicas          = var.replicas
  autoscaling       = local.autoscaling
  resources         = local.dotnet_resources
  image_pull_secret = local.pull_secret
  env               = local.dotnet_env # routes: ocelot.json (Kubernetes service names, port 8080)
  depends_on        = [module.catalog_api, module.basket_api, module.discount_api, module.ordering_api, module.shopping_aggregator]
}

# ===================================================================== UI

module "web_ui" {
  source            = "../modules/microservice"
  name              = "web-ui"
  namespace         = kubernetes_namespace_v1.this.metadata[0].name
  image             = local.image["web-ui"]
  replicas          = var.replicas
  autoscaling       = local.autoscaling
  image_pull_secret = local.pull_secret
  port              = 3000
  readiness_path    = "/api/healthz"
  liveness_path     = "/api/healthz"
  run_as_user       = 1000 # "node"
  env = {
    GATEWAY_URL       = "http://ocelot-gateway:8080"
    KIBANA_PUBLIC_URL = local.kibana_public_url
  }
  resources = {
    requests = { cpu = "100m", memory = "128Mi" }
    limits   = { memory = "384Mi" }
  }
  depends_on = [module.ocelot_gateway]
}

locals {
  alb_common = {
    "alb.ingress.kubernetes.io/scheme"      = "internet-facing"
    "alb.ingress.kubernetes.io/target-type" = "ip"
  }
  alb_tls = var.acm_certificate_arn == null ? {
    "alb.ingress.kubernetes.io/listen-ports" = jsonencode([{ HTTP = 80 }])
    } : {
    "alb.ingress.kubernetes.io/listen-ports"    = jsonencode([{ HTTP = 80 }, { HTTPS = 443 }])
    "alb.ingress.kubernetes.io/ssl-redirect"    = "443"
    "alb.ingress.kubernetes.io/certificate-arn" = var.acm_certificate_arn
  }
}

resource "kubernetes_ingress_v1" "web_ui" {
  metadata {
    name      = "web-ui"
    namespace = kubernetes_namespace_v1.this.metadata[0].name
    annotations = merge(local.alb_common, local.alb_tls, {
      "alb.ingress.kubernetes.io/healthcheck-path" = "/api/healthz"
      "alb.ingress.kubernetes.io/inbound-cidrs"    = join(",", var.ui_allowed_cidrs)
    })
  }

  spec {
    ingress_class_name = "alb"

    rule {
      host = var.ui_domain
      http {
        path {
          path      = "/"
          path_type = "Prefix"
          backend {
            service {
              name = module.web_ui.service_name
              port {
                number = module.web_ui.port
              }
            }
          }
        }
      }
    }
  }

  wait_for_load_balancer = true
}

resource "kubernetes_ingress_v1" "kibana" {
  count = var.expose_kibana ? 1 : 0

  metadata {
    name      = "kibana"
    namespace = kubernetes_namespace_v1.this.metadata[0].name
    annotations = merge(local.alb_common, local.alb_tls, {
      "alb.ingress.kubernetes.io/healthcheck-path" = "/api/status"
      "alb.ingress.kubernetes.io/inbound-cidrs"    = join(",", var.kibana_allowed_cidrs)
    })
  }

  spec {
    ingress_class_name = "alb"

    rule {
      http {
        path {
          path      = "/"
          path_type = "Prefix"
          backend {
            service {
              name = module.kibana.service_name
              port {
                number = module.kibana.port
              }
            }
          }
        }
      }
    }
  }

  wait_for_load_balancer = true

  lifecycle {
    precondition {
      condition     = length(var.kibana_allowed_cidrs) > 0
      error_message = "expose_kibana = true requires kibana_allowed_cidrs (Kibana has no authentication)."
    }
  }
}
