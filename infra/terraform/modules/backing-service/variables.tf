variable "name" {
  description = "StatefulSet / Service name = host name in the service configuration (e.g. catalogdb)."
  type        = string
}

variable "namespace" {
  type = string
}

variable "image" {
  type = string
}

variable "ports" {
  description = "Named container ports, e.g. { mongo = 27017 }."
  type        = map(number)
}

variable "env" {
  type    = map(string)
  default = {}
}

variable "secret_env" {
  type      = map(string)
  default   = {}
  sensitive = true
}

variable "args" {
  type    = list(string)
  default = []
}

variable "probe_command" {
  description = "Exec command that succeeds when the store is ready."
  type        = list(string)
}

variable "storage_size" {
  description = "Size of the persistent volume, e.g. 10Gi. null = no volume (data lost on restart)."
  type        = string
  default     = null
}

variable "storage_class" {
  type    = string
  default = "gp3"
}

variable "mount_path" {
  type    = string
  default = "/data"
}

variable "run_as_user" {
  type    = number
  default = 1000
}

variable "fs_group" {
  type    = number
  default = 1000
}

variable "resources" {
  type = object({
    requests = map(string)
    limits   = map(string)
  })
  default = {
    requests = { cpu = "100m", memory = "256Mi" }
    limits   = { memory = "1Gi" }
  }
}
