variable "region" {
  type    = string
  default = "us-east-1"
}

variable "tags" {
  type    = map(string)
  default = { Project = "shopping", ManagedBy = "terraform" }
}

variable "cluster_name" {
  description = "Name the EKS cluster (../eks) will get. Stored as a GitHub variable for the workflows."
  type        = string
  default     = "shopping"
}

# ------------------------------------------------------------------ GitHub

variable "github_owner" {
  description = "GitHub user or organisation that owns the repository."
  type        = string
}

variable "github_repository" {
  description = "Repository name (without owner)."
  type        = string
}

variable "github_environment" {
  description = "GitHub Environment used by the deploy job. Add required reviewers for a manual approval gate."
  type        = string
  default     = "production"
}

variable "github_environment_reviewer_ids" {
  description = "Numeric GitHub user ids that must approve a deployment. Empty = deploy without approval."
  type        = list(number)
  default     = []
}

variable "create_github_oidc_provider" {
  description = "Set false when token.actions.githubusercontent.com already exists in this AWS account."
  type        = bool
  default     = true
}

variable "deploy_role_policy_arns" {
  description = <<-EOT
    Policies of the role that applies the infrastructure (VPC, EKS, IAM, ...). Creating an EKS platform needs very
    broad rights, hence AdministratorAccess by default. Restrict it (permission boundary / custom policy) for a
    shared account. The role can only be assumed from the main branch / the GitHub environment.
  EOT
  type        = list(string)
  default     = ["arn:aws:iam::aws:policy/AdministratorAccess"]
}

# ------------------------------------------------------------------ Docker Hub

variable "dockerhub_username" {
  description = "Docker Hub user (also the namespace of the repositories unless dockerhub_namespace is set)."
  type        = string
}

variable "dockerhub_password" {
  description = "Docker Hub account password. Only used by this stack to create repositories and access tokens (the Docker Hub API refuses personal access tokens for that). It is not stored anywhere else."
  type        = string
  sensitive   = true
}

variable "dockerhub_namespace" {
  description = "Docker Hub organisation. Defaults to dockerhub_username."
  type        = string
  default     = null
}

variable "private_repositories" {
  description = "Private repositories need an image pull secret in the cluster (created by the workflow from DOCKERHUB_PULL_TOKEN). The free Docker Hub plan allows one private repository only."
  type        = bool
  default     = false
}

variable "image_repositories" {
  description = "Docker Hub repositories to create (one per deployable)."
  type        = map(string)
  default = {
    "shopping-catalog-api"   = "Catalog.API - products (MongoDB)"
    "shopping-basket-api"    = "Basket.API - shopping carts (Redis), checkout events (RabbitMQ)"
    "shopping-discount-api"  = "Discount.API - coupons REST (PostgreSQL)"
    "shopping-discount-grpc" = "Discount.Grpc - coupons gRPC used by Basket.API"
    "shopping-ordering-api"  = "Ordering.API - orders (SQL Server), consumes checkout events"
    "shopping-aggregator"    = "Shopping.Aggregator - catalog + basket + orders in one call"
    "shopping-gateway"       = "Ocelot API gateway"
    "shopping-web-ui"        = "Next.js storefront / admin UI"
  }
}
