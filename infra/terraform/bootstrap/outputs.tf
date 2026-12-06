output "state_bucket" {
  description = "Backend bucket for ../eks and ../workloads."
  value       = aws_s3_bucket.state.bucket
}

output "deploy_role_arn" {
  description = "Role assumed by the GitHub Actions deploy jobs."
  value       = aws_iam_role.deploy.arn
}

output "dockerhub_repositories" {
  value = [for r in dockerhub_repository.images : "${r.namespace}/${r.name}"]
}

output "github_secrets_set" {
  description = "Names only. SENDGRID_API_KEY (optional) is not managed here: add it by hand when you want e-mails."
  value       = sort(keys(github_actions_secret.this))
}

output "backend_config" {
  description = "Arguments for `terraform init` of ../eks and ../workloads."
  value       = "-backend-config=\"bucket=${aws_s3_bucket.state.bucket}\" -backend-config=\"region=${var.region}\""
}
