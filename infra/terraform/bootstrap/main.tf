data "aws_caller_identity" "current" {}

locals {
  account_id          = data.aws_caller_identity.current.account_id
  repo_full_name      = "${var.github_owner}/${var.github_repository}"
  dockerhub_namespace = coalesce(var.dockerhub_namespace, var.dockerhub_username)
  state_bucket        = lower("${var.github_repository}-tfstate-${local.account_id}")
}

# ===================================================================== Terraform state (S3 with native locking)

resource "aws_s3_bucket" "state" {
  bucket = local.state_bucket

  lifecycle {
    prevent_destroy = true
  }
}

resource "aws_s3_bucket_versioning" "state" {
  bucket = aws_s3_bucket.state.id
  versioning_configuration {
    status = "Enabled"
  }
}

resource "aws_s3_bucket_server_side_encryption_configuration" "state" {
  bucket = aws_s3_bucket.state.id
  rule {
    apply_server_side_encryption_by_default {
      sse_algorithm = "AES256"
    }
  }
}

resource "aws_s3_bucket_public_access_block" "state" {
  bucket                  = aws_s3_bucket.state.id
  block_public_acls       = true
  block_public_policy     = true
  ignore_public_acls      = true
  restrict_public_buckets = true
}

data "aws_iam_policy_document" "state_tls_only" {
  statement {
    sid       = "DenyInsecureTransport"
    effect    = "Deny"
    actions   = ["s3:*"]
    resources = [aws_s3_bucket.state.arn, "${aws_s3_bucket.state.arn}/*"]

    principals {
      type        = "*"
      identifiers = ["*"]
    }
    condition {
      test     = "Bool"
      variable = "aws:SecureTransport"
      values   = ["false"]
    }
  }
}

resource "aws_s3_bucket_policy" "state" {
  bucket = aws_s3_bucket.state.id
  policy = data.aws_iam_policy_document.state_tls_only.json

  depends_on = [aws_s3_bucket_public_access_block.state]
}

# ===================================================================== GitHub Actions -> AWS (OIDC, no stored keys)

resource "aws_iam_openid_connect_provider" "github" {
  count = var.create_github_oidc_provider ? 1 : 0

  url            = "https://token.actions.githubusercontent.com"
  client_id_list = ["sts.amazonaws.com"]
}

data "aws_iam_openid_connect_provider" "github" {
  count = var.create_github_oidc_provider ? 0 : 1
  url   = "https://token.actions.githubusercontent.com"
}

locals {
  oidc_provider_arn = var.create_github_oidc_provider ? aws_iam_openid_connect_provider.github[0].arn : data.aws_iam_openid_connect_provider.github[0].arn
}

data "aws_iam_policy_document" "deploy_trust" {
  statement {
    actions = ["sts:AssumeRoleWithWebIdentity"]

    principals {
      type        = "Federated"
      identifiers = [local.oidc_provider_arn]
    }
    condition {
      test     = "StringEquals"
      variable = "token.actions.githubusercontent.com:aud"
      values   = ["sts.amazonaws.com"]
    }
    # Only jobs that run in the GitHub environment (=> approval gate + branch policy) may deploy.
    condition {
      test     = "StringEquals"
      variable = "token.actions.githubusercontent.com:sub"
      values   = ["repo:${local.repo_full_name}:environment:${var.github_environment}"]
    }
  }
}

resource "aws_iam_role" "deploy" {
  name                 = "${var.cluster_name}-github-deploy"
  assume_role_policy   = data.aws_iam_policy_document.deploy_trust.json
  max_session_duration = 7200
}

resource "aws_iam_role_policy_attachment" "deploy" {
  for_each   = toset(var.deploy_role_policy_arns)
  role       = aws_iam_role.deploy.name
  policy_arn = each.value
}

# ===================================================================== Docker Hub repositories

resource "dockerhub_repository" "images" {
  for_each = var.image_repositories

  namespace        = local.dockerhub_namespace
  name             = each.key
  description      = each.value
  private          = var.private_repositories
  full_description = "${each.value}\n\nBuilt and pushed by the GitHub Actions workflow of https://github.com/${local.repo_full_name}."
}

# Least-privilege tokens: CI may push, the cluster may only pull.
resource "dockerhub_token" "push" {
  label  = "${var.github_repository}-github-actions"
  scopes = ["repo:write"]
}

resource "dockerhub_token" "pull" {
  label  = "${var.github_repository}-eks-pull"
  scopes = ["repo:read"]
}

# ===================================================================== generated credentials of the data stores
# CAUTION: databases keep the password they were first started with. Do not rotate these by recreating the
# random resources once the cluster holds data.

resource "random_password" "postgres" {
  length  = 24
  special = false
}

resource "random_password" "mssql" {
  length      = 24
  special     = false
  min_upper   = 2
  min_lower   = 2
  min_numeric = 2
}

resource "random_password" "rabbitmq" {
  length  = 24
  special = false
}

# ===================================================================== GitHub: variables, secrets, environment

resource "github_repository_environment" "deploy" {
  repository  = var.github_repository
  environment = var.github_environment

  dynamic "reviewers" {
    for_each = length(var.github_environment_reviewer_ids) > 0 ? [1] : []
    content {
      users = var.github_environment_reviewer_ids
    }
  }

  deployment_branch_policy {
    protected_branches     = false
    custom_branch_policies = true
  }
}

resource "github_repository_environment_deployment_policy" "main" {
  repository     = var.github_repository
  environment    = github_repository_environment.deploy.environment
  branch_pattern = "main"
}

locals {
  github_variables = {
    AWS_REGION          = var.region
    AWS_DEPLOY_ROLE_ARN = aws_iam_role.deploy.arn
    EKS_CLUSTER_NAME    = var.cluster_name
    TF_STATE_BUCKET     = aws_s3_bucket.state.bucket
    DOCKERHUB_NAMESPACE = local.dockerhub_namespace
    DOCKERHUB_USERNAME  = var.dockerhub_username
    PRIVATE_REGISTRY    = tostring(var.private_repositories)
  }
  github_secrets = {
    DOCKERHUB_TOKEN      = dockerhub_token.push.token
    DOCKERHUB_PULL_TOKEN = dockerhub_token.pull.token
    POSTGRES_PASSWORD    = random_password.postgres.result
    MSSQL_SA_PASSWORD    = random_password.mssql.result
    RABBITMQ_PASSWORD    = random_password.rabbitmq.result
  }
}

resource "github_actions_variable" "this" {
  for_each = local.github_variables

  repository    = var.github_repository
  variable_name = each.key
  value         = each.value
}

resource "github_actions_secret" "this" {
  for_each = nonsensitive(toset(keys(local.github_secrets)))

  repository      = var.github_repository
  secret_name     = each.key
  plaintext_value = local.github_secrets[each.key]
}
