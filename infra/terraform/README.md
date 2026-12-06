# Terraform: AWS EKS, Docker Hub, GitHub

Three independent stacks (each with its own state) plus two modules:

| Stack | Creates | Run by |
| --- | --- | --- |
| `bootstrap` | S3 state bucket (versioned, encrypted, native locking), GitHub OIDC provider + `…-github-deploy` role, Docker Hub repositories and two access tokens (push / pull), generated DB passwords, GitHub Actions variables + secrets, GitHub environment `production` | you, once, from a workstation (local state) |
| `eks` | VPC (3 AZs, private nodes, NAT), EKS 1.33 with a managed node group, add-ons, `gp3` storage class, AWS Load Balancer Controller | workflow `terraform` (or you) |
| `workloads` | namespace, MongoDB, Redis, PostgreSQL, SQL Server, RabbitMQ, Elasticsearch, Kibana (+ data view job), 7 .NET services, UI, ALB ingress | workflow `cd` on every push to `main`, or `terraform` |

`modules/microservice` (Deployment, Service, HPA, PDB, probes `/hc` + `/live`, non-root, Secret for connection strings) and `modules/backing-service` (StatefulSet + EBS volume + Service) are used by `workloads`. Kubernetes service names equal the compose service names, so `ocelot.json` and every connection string work unchanged.

## Prerequisites

- Terraform >= 1.10, AWS CLI with admin credentials for the target account (bootstrap only), `kubectl`.
- A GitHub repository and a **fine-grained token** with *Administration*, *Environments*, *Secrets*, *Variables* (read/write) on it: `export GITHUB_TOKEN=...`
- A Docker Hub account. The Docker Hub API only accepts the **account password** (not a token) for creating repositories and tokens; it is used by `bootstrap` only.

## 1. Bootstrap (once)

```bash
cd infra/terraform/bootstrap
cat > terraform.tfvars <<'EOF'
region             = "us-east-1"
github_owner       = "your-user-or-org"
github_repository  = "dotnetcore-microservices"
dockerhub_username = "your-dockerhub-user"
# github_environment_reviewer_ids = [1234567]   # numeric user ids => manual approval before every deploy
EOF
export TF_VAR_dockerhub_password='...'          # never commit it
terraform init
terraform apply
```

Result: repositories on Docker Hub, `AWS_REGION`, `AWS_DEPLOY_ROLE_ARN`, `EKS_CLUSTER_NAME`, `TF_STATE_BUCKET`, `DOCKERHUB_*` variables and `DOCKERHUB_TOKEN`, `DOCKERHUB_PULL_TOKEN`, `POSTGRES_PASSWORD`, `MSSQL_SA_PASSWORD`, `RABBITMQ_PASSWORD` secrets on the GitHub repository. Keep `bootstrap/terraform.tfstate` safe (it is git-ignored; it holds the generated passwords) - e.g. copy it to a password manager or migrate it to the bucket with a `backend "s3"` block.

Optional: add the secret `SENDGRID_API_KEY` by hand to get order e-mails.

## 2. Cluster and application (pipeline)

Push to `main`. `ci.yml` validates, then you run **Actions -> terraform -> Run workflow** with `stack=eks`, `action=apply` once to create the cluster (about 15 minutes). From then on `cd.yml` builds the images, pushes `sha-<commit>` and `latest` to Docker Hub and applies `workloads` with that tag; the job waits for every rollout and prints the UI address in the run summary. Tagging `v1.2.3` deploys the tag `1.2.3`.

Optional repository variables for the workflows: `UI_DOMAIN`, `ACM_CERTIFICATE_ARN` (enables HTTPS + redirect), `UI_ALLOWED_CIDRS`, `EXPOSE_KIBANA=true` with `KIBANA_ALLOWED_CIDRS` (Kibana has no login, public exposure is refused), `EKS_ADMIN_ARNS`, `API_ACCESS_CIDRS` (comma separated).

The same thing by hand:

```bash
BUCKET=$(terraform -chdir=infra/terraform/bootstrap output -raw state_bucket)
for stack in eks workloads; do terraform -chdir=infra/terraform/$stack init -backend-config="bucket=$BUCKET" -backend-config="region=us-east-1"; done
terraform -chdir=infra/terraform/eks apply
aws eks update-kubeconfig --region us-east-1 --name shopping
terraform -chdir=infra/terraform/workloads apply -var docker_registry=your-dockerhub-user -var image_tag=latest \
  -var postgres_password=... -var mssql_sa_password=... -var rabbitmq_password=...
```

## Operating it

```bash
kubectl -n shopping get pods
kubectl -n shopping logs deploy/catalog-api | jq 'select(.CorrelationId=="<id>")'   # JSON logs on stdout
kubectl -n shopping port-forward svc/kibana 5601:5601                               # when Kibana is not exposed
```

Trace a failed request exactly as described in the root README: take the correlation id from the UI error box / response header and search `CorrelationId : "<id>"` in Kibana.

## Notes and trade-offs

- **Security of the pipeline**: GitHub Actions authenticates with OIDC; the role can only be assumed by jobs of the `production` environment (restricted to `main`). It has `AdministratorAccess` by default because creating VPC/EKS/IAM needs very broad rights - narrow it with `deploy_role_policy_arns` for a shared account. State lives in an encrypted, versioned, private bucket and contains the generated passwords.
- **Cost**: 1 NAT gateway (`single_nat_gateway=false` for one per AZ), 3 x `m6i.large`, EKS control plane, ALB(s), EBS volumes. Run `terraform.yml` with `destroy` for `workloads` first, then `eks`.
- **Data stores in the cluster** are single instances with EBS volumes - fine for demo / staging. Production: managed services and new connection strings in `workloads/main.tf`.
- **Passwords** are used inside connection strings: generated ones contain only letters and digits; if you set your own avoid `;` and `=`.
- **Network policies** are not defined (the VPC CNI policy engine is off by default); the Elasticsearch/Kibana pair has security disabled and is only reachable inside the cluster.
- `kubernetes`/`helm` providers are configured from the cluster of the same stack (`eks`) or a data source (`workloads`); that is why cluster and workloads are separate stacks.
