terraform {
  required_version = ">= 1.10"

  required_providers {
    aws = {
      source  = "hashicorp/aws"
      version = ">= 5.95, < 7.0"
    }
    github = {
      source  = "integrations/github"
      version = "~> 6.6"
    }
    random = {
      source  = "hashicorp/random"
      version = "~> 3.7"
    }
    dockerhub = {
      source  = "BarnabyShearer/dockerhub"
      version = "~> 0.0.15"
    }
  }

  # Local state on purpose: this stack creates the bucket that holds the state of ../eks and ../workloads.
  # Keep the generated terraform.tfstate safe (it is git-ignored) or migrate it to the bucket afterwards:
  #   terraform init -migrate-state -backend-config="bucket=<state_bucket output>" ...   (see README)
}

provider "aws" {
  region = var.region

  default_tags {
    tags = var.tags
  }
}

# GITHUB_TOKEN env var (fine-grained PAT: Actions secrets + variables + Environments + Administration: write)
provider "github" {
  owner = var.github_owner
}

# Docker Hub account login. NOTE: the provider needs the account PASSWORD (a personal access token does not work).
provider "dockerhub" {
  username = var.dockerhub_username
  password = var.dockerhub_password
}
