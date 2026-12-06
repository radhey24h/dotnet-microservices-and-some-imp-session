variable "region" {
  type    = string
  default = "us-east-1"
}

variable "cluster_name" {
  description = "Name of the EKS cluster created by ../eks."
  type        = string
  default     = "shopping"
}

variable "namespace" {
  type    = string
  default = "shopping"
}

variable "tags" {
  type    = map(string)
  default = { Project = "shopping", ManagedBy = "terraform" }
}

# ------------------------------------------------------------------ images

variable "docker_registry" {
  description = "Docker Hub namespace that holds the images (the user / organisation), e.g. \"acme\"."
  type        = string
}

variable "image_tag" {
  description = "Tag to deploy. The CD workflow passes the commit based tag it just pushed."
  type        = string
  default     = "latest"
}

variable "dockerhub_username" {
  description = "Only for PRIVATE Docker Hub repositories: user used to create the image pull secret."
  type        = string
  default     = null
}

variable "dockerhub_token" {
  description = "Only for PRIVATE Docker Hub repositories: access token (read only is enough)."
  type        = string
  default     = null
  sensitive   = true
}

# ------------------------------------------------------------------ secrets

variable "postgres_password" {
  type      = string
  sensitive = true
}

variable "mssql_sa_password" {
  description = "SQL Server SA password (min. 8 chars, upper/lower/digit/symbol rules of SQL Server)."
  type        = string
  sensitive   = true
}

variable "rabbitmq_password" {
  type      = string
  sensitive = true
}

variable "sendgrid_api_key" {
  description = "Optional. Without a key order confirmation e-mails are skipped."
  type        = string
  default     = ""
  sensitive   = true
}

variable "postgres_user" {
  type    = string
  default = "shopadmin"
}

variable "rabbitmq_user" {
  description = "RabbitMQ only lets the built-in `guest` user connect from localhost, so use another one."
  type        = string
  default     = "shop"
}

# ------------------------------------------------------------------ sizing

variable "aspnetcore_environment" {
  description = "Production hides Swagger UI and detailed errors."
  type        = string
  default     = "Production"
}

variable "replicas" {
  description = "Minimum replicas of every stateless service (the HPA scales up to 2x)."
  type        = number
  default     = 2
}

variable "storage_sizes" {
  type = object({
    mongo         = optional(string, "10Gi")
    postgres      = optional(string, "10Gi")
    mssql         = optional(string, "20Gi")
    rabbitmq      = optional(string, "5Gi")
    elasticsearch = optional(string, "30Gi")
  })
  default = {}
}

# ------------------------------------------------------------------ exposure

variable "ui_domain" {
  description = "Host name of the UI (a CNAME to the ALB). null = reachable through the raw ALB address."
  type        = string
  default     = null
}

variable "acm_certificate_arn" {
  description = "ACM certificate for HTTPS on the UI (and Kibana) load balancers. null = HTTP only."
  type        = string
  default     = null
}

variable "ui_allowed_cidrs" {
  description = "Who may reach the UI load balancer."
  type        = list(string)
  default     = ["0.0.0.0/0"]
}

variable "expose_kibana" {
  description = "Create an internet-facing ALB for Kibana (needed for the \"Trace in Kibana\" links of the UI)."
  type        = bool
  default     = false
}

variable "kibana_allowed_cidrs" {
  description = "Who may reach Kibana. It has no login, so keep this restricted (office / VPN ranges)!"
  type        = list(string)
  default     = []

  validation {
    condition     = !contains(var.kibana_allowed_cidrs, "0.0.0.0/0")
    error_message = "Kibana has no authentication; do not open it to 0.0.0.0/0."
  }
}

variable "kibana_public_url" {
  description = "Override of the Kibana URL shown in the UI (e.g. when Kibana sits behind your own proxy / VPN name)."
  type        = string
  default     = ""
}
