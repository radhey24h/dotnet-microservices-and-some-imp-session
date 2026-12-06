variable "name" {
  description = "Deployment / Service name. Must equal the host name used in the service configuration (e.g. catalog-api)."
  type        = string
}

variable "namespace" {
  type = string
}

variable "image" {
  description = "Full image reference, e.g. docker.io/acme/shopping-catalog-api:1.2.3"
  type        = string
}

variable "replicas" {
  description = "Initial replicas. Later changes of the count are owned by the HPA / kubectl scale and ignored by Terraform."
  type        = number
  default     = 2
}

variable "port" {
  description = "Main container port."
  type        = number
  default     = 8080
}

variable "extra_ports" {
  description = "More named ports, e.g. { health = 8081 }. A port named \"grpc\" is published as h2c."
  type        = map(number)
  default     = {}
}

variable "probe_port" {
  description = "Port used by the HTTP probes (defaults to `port`)."
  type        = number
  default     = null
}

variable "readiness_path" {
  type    = string
  default = "/hc"
}

variable "liveness_path" {
  type    = string
  default = "/live"
}

variable "env" {
  description = "Plain environment variables."
  type        = map(string)
  default     = {}
}

variable "secret_env" {
  description = "Environment variables stored in a Kubernetes Secret."
  type        = map(string)
  default     = {}
  sensitive   = true
}

variable "args" {
  type    = list(string)
  default = []
}

variable "run_as_user" {
  description = "Numeric non-root user. 1654 = $APP_UID of the .NET images, 1000 = node / kibana."
  type        = number
  default     = 1654
}

variable "resources" {
  type = object({
    requests = map(string)
    limits   = map(string)
  })
  default = {
    requests = { cpu = "100m", memory = "192Mi" }
    limits   = { memory = "512Mi" }
  }
}

variable "autoscaling" {
  type = object({
    enabled      = bool
    min_replicas = optional(number, 2)
    max_replicas = optional(number, 4)
    cpu_percent  = optional(number, 70)
  })
  default = { enabled = false }
}

variable "image_pull_secret" {
  description = "Name of a docker-registry secret (only needed for private Docker Hub repositories)."
  type        = string
  default     = null
}

variable "labels" {
  type    = map(string)
  default = {}
}
