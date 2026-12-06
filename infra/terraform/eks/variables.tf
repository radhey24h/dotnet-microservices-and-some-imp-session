variable "region" {
  type    = string
  default = "us-east-1"
}

variable "cluster_name" {
  type    = string
  default = "shopping"
}

variable "kubernetes_version" {
  type    = string
  default = "1.33"
}

variable "tags" {
  type    = map(string)
  default = { Project = "shopping", ManagedBy = "terraform" }
}

# ------------------------------------------------------------------ network

variable "vpc_cidr" {
  type    = string
  default = "10.20.0.0/16"
}

variable "az_count" {
  type    = number
  default = 3
}

variable "single_nat_gateway" {
  description = "One shared NAT gateway (cheap) instead of one per AZ (highly available)."
  type        = bool
  default     = true
}

# ------------------------------------------------------------------ nodes

variable "node_instance_types" {
  description = "SQL Server and Elasticsearch each request 2 GiB, so use at least 8 GiB nodes."
  type        = list(string)
  default     = ["m6i.large"]
}

variable "node_capacity_type" {
  description = "ON_DEMAND or SPOT."
  type        = string
  default     = "ON_DEMAND"
}

variable "node_min_size" {
  type    = number
  default = 2
}

variable "node_desired_size" {
  type    = number
  default = 3
}

variable "node_max_size" {
  type    = number
  default = 6
}

# ------------------------------------------------------------------ access

variable "api_access_cidrs" {
  description = "Who may reach the public Kubernetes API endpoint. Restrict this to your office / CI ranges when possible (GitHub-hosted runners need 0.0.0.0/0 or a self-hosted runner)."
  type        = list(string)
  default     = ["0.0.0.0/0"]
}

variable "admin_principal_arns" {
  description = "Extra IAM roles / users that get cluster-admin (the identity running Terraform always does)."
  type        = list(string)
  default     = []
}

variable "alb_controller_chart_version" {
  type    = string
  default = "1.13.0"
}
