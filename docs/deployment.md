# Deployment Guide

## Table of Contents
- [Deployment Options](#deployment-options)
- [Docker Deployment](#docker-deployment)
- [Kubernetes Deployment](#kubernetes-deployment)
- [Kubernetes CronJobs](#kubernetes-cronjobs)
- [KEDA Auto-scaling](#keda-auto-scaling)
- [Helm Charts](#helm-charts)
- [CI/CD Pipeline](#cicd-pipeline)
- [Monitoring Setup](#monitoring-setup)
- [Production Checklist](#production-checklist)

## Deployment Options

### Overview

| Deployment Type | Use Case | Pros | Cons |
|----------------|----------|------|------|
| **Embedded** | Small apps | Simple, no extra infrastructure | Shares resources with app |
| **Sidecar** | Microservices | Isolated, easy scaling | More complex networking |
| **Standalone Service** | Medium scale | Independent scaling | Requires service mesh |
| **Kubernetes CronJobs** | Large scale | Massive scale, cost-effective | More operational overhead |

### Decision Matrix

```mermaid
graph TD
    A[Start] --> B{Event Volume?}
    B -->|< 100K/day| C[Embedded]
    B -->|100K-1M/day| D[Sidecar/Service]
    B -->|> 1M/day| E[Kubernetes CronJobs]
    
    C --> F[Single Container]
    D --> G[Multiple Containers]
    E --> H[Job-based Processing]
```

## Docker Deployment

### Dockerfile

```dockerfile
# Build stage
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

# Copy and restore
COPY *.sln .
COPY src/**/*.csproj ./src/
COPY tests/**/*.csproj ./tests/
RUN dotnet restore

# Copy source and build
COPY . .
RUN dotnet build -c Release --no-restore

# Test stage (optional)
FROM build AS test
RUN dotnet test -c Release --no-build --logger "console;verbosity=normal"

# Publish stage
FROM build AS publish
RUN dotnet publish src/Wolverine/Cli/Critter.Analytics.Cli.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app

# Add non-root user
RUN groupadd -r analytics && useradd -r -g analytics analytics

# Install tools for health checks
RUN apt-get update && \
    apt-get install -y curl && \
    rm -rf /var/lib/apt/lists/*

# Copy published app
COPY --from=publish /app/publish .

# Create directories for analytics
RUN mkdir -p /tmp/analytics/buffer && \
    mkdir -p /tmp/analytics/exports && \
    chown -R analytics:analytics /tmp/analytics

# Switch to non-root user
USER analytics

# Health check
HEALTHCHECK --interval=30s --timeout=3s --start-period=5s --retries=3 \
    CMD dotnet Critter.Analytics.Cli.dll healthcheck || exit 1

# Default to CLI mode
ENTRYPOINT ["dotnet", "Critter.Analytics.Cli.dll"]
CMD ["--help"]
```

### Docker Compose

```yaml
version: '3.8'

services:
  postgres:
    image: postgres:16-alpine
    environment:
      POSTGRES_DB: marten
      POSTGRES_USER: marten
      POSTGRES_PASSWORD: marten
    volumes:
      - postgres_data:/var/lib/postgresql/data
    ports:
      - "5432:5432"
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U marten"]
      interval: 10s
      timeout: 5s
      retries: 5

  analytics:
    build:
      context: .
      dockerfile: Dockerfile
    depends_on:
      postgres:
        condition: service_healthy
    environment:
      ConnectionStrings__DefaultConnection: "Host=postgres;Database=marten;Username=marten;Password=marten"
      Analytics__EnableRealTimeExport: "true"
      Analytics__Storage__Provider: "LocalFiles"
      Analytics__Storage__LocalFiles__BasePath: "/tmp/analytics/exports"
      ASPNETCORE_ENVIRONMENT: "Development"
    volumes:
      - analytics_data:/tmp/analytics
    restart: unless-stopped
    command: ["service"] # Run as service instead of CLI

  # Optional: Prometheus for metrics
  prometheus:
    image: prom/prometheus:latest
    volumes:
      - ./prometheus.yml:/etc/prometheus/prometheus.yml
      - prometheus_data:/prometheus
    ports:
      - "9090:9090"
    command:
      - '--config.file=/etc/prometheus/prometheus.yml'
      - '--storage.tsdb.path=/prometheus'

volumes:
  postgres_data:
  analytics_data:
  prometheus_data:
```

## Kubernetes Deployment

### Namespace and Secrets

```yaml
# namespace.yaml
apiVersion: v1
kind: Namespace
metadata:
  name: analytics
  labels:
    name: analytics
    monitoring: enabled

---
# secrets.yaml
apiVersion: v1
kind: Secret
metadata:
  name: postgres-secret
  namespace: analytics
type: Opaque
stringData:
  connection-string: "Host=postgres;Database=marten;Username=marten;Password=marten"

---
# aws-credentials.yaml (if not using IAM roles)
apiVersion: v1
kind: Secret
metadata:
  name: aws-credentials
  namespace: analytics
type: Opaque
stringData:
  access-key-id: "AKIA..."
  secret-access-key: "..."
```

### Main Deployment

```yaml
# deployment.yaml
apiVersion: apps/v1
kind: Deployment
metadata:
  name: analytics-processor
  namespace: analytics
  labels:
    app: analytics-processor
    version: v1
spec:
  replicas: 3
  strategy:
    type: RollingUpdate
    rollingUpdate:
      maxSurge: 1
      maxUnavailable: 0
  selector:
    matchLabels:
      app: analytics-processor
  template:
    metadata:
      labels:
        app: analytics-processor
        version: v1
      annotations:
        prometheus.io/scrape: "true"
        prometheus.io/port: "8080"
        prometheus.io/path: "/metrics"
    spec:
      serviceAccountName: analytics-processor
      
      # Anti-affinity for high availability
      affinity:
        podAntiAffinity:
          preferredDuringSchedulingIgnoredDuringExecution:
          - weight: 100
            podAffinityTerm:
              labelSelector:
                matchLabels:
                  app: analytics-processor
              topologyKey: kubernetes.io/hostname
      
      # Init container to wait for database
      initContainers:
      - name: wait-for-db
        image: busybox:1.35
        command: ['sh', '-c', 'until nc -z postgres 5432; do sleep 2; done;']
      
      containers:
      - name: analytics
        image: myregistry/analytics-processor:latest
        imagePullPolicy: Always
        
        args: ["service"] # Run as long-running service
        
        env:
        - name: DOTNET_ENVIRONMENT
          value: "Production"
        - name: ConnectionStrings__DefaultConnection
          valueFrom:
            secretKeyRef:
              name: postgres-secret
              key: connection-string
        
        envFrom:
        - configMapRef:
            name: analytics-config
        - secretRef:
            name: analytics-secrets
            optional: true
        
        ports:
        - name: http
          containerPort: 8080
          protocol: TCP
        
        resources:
          requests:
            memory: "256Mi"
            cpu: "100m"
            ephemeral-storage: "1Gi"
          limits:
            memory: "1Gi"
            cpu: "500m"
            ephemeral-storage: "5Gi"
        
        livenessProbe:
          httpGet:
            path: /health/live
            port: http
          initialDelaySeconds: 30
          periodSeconds: 30
          timeoutSeconds: 5
          failureThreshold: 3
        
        readinessProbe:
          httpGet:
            path: /health/ready
            port: http
          initialDelaySeconds: 10
          periodSeconds: 10
          timeoutSeconds: 5
          failureThreshold: 3
        
        startupProbe:
          httpGet:
            path: /health/startup
            port: http
          initialDelaySeconds: 0
          periodSeconds: 10
          timeoutSeconds: 5
          failureThreshold: 30
        
        volumeMounts:
        - name: tmp-storage
          mountPath: /tmp
        - name: cache
          mountPath: /app/cache
        
        # Security context
        securityContext:
          runAsNonRoot: true
          runAsUser: 1000
          allowPrivilegeEscalation: false
          readOnlyRootFilesystem: true
          capabilities:
            drop:
            - ALL
      
      volumes:
      - name: tmp-storage
        emptyDir:
          sizeLimit: 2Gi
      - name: cache
        emptyDir:
          sizeLimit: 1Gi
      
      # Pod disruption budget
      terminationGracePeriodSeconds: 30
```

### Service and Ingress

```yaml
# service.yaml
apiVersion: v1
kind: Service
metadata:
  name: analytics-processor
  namespace: analytics
  labels:
    app: analytics-processor
spec:
  type: ClusterIP
  selector:
    app: analytics-processor
  ports:
  - name: http
    port: 80
    targetPort: http
    protocol: TCP
  - name: metrics
    port: 8080
    targetPort: http
    protocol: TCP

---
# ingress.yaml (optional, for external access)
apiVersion: networking.k8s.io/v1
kind: Ingress
metadata:
  name: analytics-processor
  namespace: analytics
  annotations:
    nginx.ingress.kubernetes.io/rewrite-target: /
    cert-manager.io/cluster-issuer: letsencrypt-prod
spec:
  ingressClassName: nginx
  tls:
  - hosts:
    - analytics.example.com
    secretName: analytics-tls
  rules:
  - host: analytics.example.com
    http:
      paths:
      - path: /
        pathType: Prefix
        backend:
          service:
            name: analytics-processor
            port:
              number: 80
```

## Kubernetes CronJobs

### Daily Full Export

```yaml
apiVersion: batch/v1
kind: CronJob
metadata:
  name: analytics-daily-export
  namespace: analytics
spec:
  schedule: "0 2 * * *" # 2 AM daily
  concurrencyPolicy: Forbid
  successfulJobsHistoryLimit: 3
  failedJobsHistoryLimit: 5
  jobTemplate:
    spec:
      ttlSecondsAfterFinished: 86400 # Clean up after 24 hours
      activeDeadlineSeconds: 14400   # 4 hour timeout
      backoffLimit: 2
      template:
        spec:
          restartPolicy: OnFailure
          serviceAccountName: analytics-processor
          
          # Use dedicated node pool for batch jobs
          nodeSelector:
            workload-type: batch
          
          tolerations:
          - key: batch
            operator: Equal
            value: "true"
            effect: NoSchedule
          
          containers:
          - name: exporter
            image: myregistry/analytics-processor:latest
            args:
              - "full"
              - "--schedule"
              - "daily"
              - "--timeout"
              - "4h"
            
            env:
            - name: ConnectionStrings__DefaultConnection
              valueFrom:
                secretKeyRef:
                  name: postgres-secret
                  key: connection-string
            
            envFrom:
            - configMapRef:
                name: analytics-config
            
            resources:
              requests:
                memory: "1Gi"
                cpu: "500m"
              limits:
                memory: "4Gi"
                cpu: "2"
```

### Hourly Incremental Export

```yaml
apiVersion: batch/v1
kind: CronJob
metadata:
  name: analytics-hourly-export
  namespace: analytics
spec:
  schedule: "15 * * * *" # 15 minutes past each hour
  concurrencyPolicy: Allow # Allow overlapping
  successfulJobsHistoryLimit: 5
  failedJobsHistoryLimit: 10
  jobTemplate:
    spec:
      ttlSecondsAfterFinished: 3600 # Clean up after 1 hour
      activeDeadlineSeconds: 1800   # 30 minute timeout
      backoffLimit: 3
      parallelism: 3 # Run 3 pods in parallel
      template:
        spec:
          restartPolicy: OnFailure
          serviceAccountName: analytics-processor
          containers:
          - name: exporter
            image: myregistry/analytics-processor:latest
            args:
              - "incremental"
              - "--schedule"
              - "hourly"
              - "--timeout"
              - "30m"
            
            envFrom:
            - configMapRef:
                name: analytics-config
            - secretRef:
                name: analytics-secrets
            
            resources:
              requests:
                memory: "256Mi"
                cpu: "100m"
              limits:
                memory: "1Gi"
                cpu: "500m"
```

## KEDA Auto-scaling

### Install KEDA

```bash
# Using Helm
helm repo add kedacore https://kedacore.github.io/charts
helm repo update
helm install keda kedacore/keda --namespace keda --create-namespace

# Verify installation
kubectl get pods -n keda
```

### ScaledObject Configuration

```yaml
apiVersion: keda.sh/v1alpha1
kind: ScaledObject
metadata:
  name: analytics-processor-scaler
  namespace: analytics
spec:
  scaleTargetRef:
    name: analytics-processor
  
  minReplicaCount: 2
  maxReplicaCount: 20
  cooldownPeriod: 60
  pollingInterval: 30
  
  triggers:
  # Scale based on PostgreSQL queue
  - type: postgresql
    metadata:
      connectionFromEnv: ConnectionStrings__DefaultConnection
      query: |
        SELECT COUNT(*) 
        FROM wolverine_inbox 
        WHERE message_type LIKE '%ProcessBufferedEvents%'
        AND status = 'Incoming'
      targetQueryValue: "10"
  
  # Scale based on CPU
  - type: cpu
    metadata:
      type: Utilization
      value: "70"
  
  # Scale based on memory
  - type: memory
    metadata:
      type: Utilization
      value: "80"
  
  # Time-based scaling
  - type: cron
    metadata:
      timezone: America/New_York
      start: "0 8 * * 1-5"
      end: "0 18 * * 1-5"
      desiredReplicas: "5"
```

## Helm Charts

### Chart Structure

```
analytics-helm/
├── Chart.yaml
├── values.yaml
├── values.prod.yaml
├── values.dev.yaml
├── templates/
│   ├── deployment.yaml
│   ├── service.yaml
│   ├── configmap.yaml
│   ├── secrets.yaml
│   ├── cronjobs.yaml
│   ├── keda-scaledobject.yaml
│   ├── serviceaccount.yaml
│   ├── rbac.yaml
│   └── _helpers.tpl
└── charts/
```

### Chart.yaml

```yaml
apiVersion: v2
name: wolverine-marten-analytics
description: Analytics export system for Wolverine/Marten applications
type: application
version: 1.0.0
appVersion: "1.0.0"
keywords:
  - analytics
  - wolverine
  - marten
  - event-sourcing
dependencies:
  - name: postgresql
    version: "12.x.x"
    repository: "https://charts.bitnami.com/bitnami"
    condition: postgresql.enabled
```

### values.yaml

```yaml
# Default values
replicaCount: 3

image:
  repository: myregistry/analytics-processor
  pullPolicy: IfNotPresent
  tag: latest

imagePullSecrets: []
nameOverride: ""
fullnameOverride: ""

serviceAccount:
  create: true
  annotations:
    eks.amazonaws.com/role-arn: "" # AWS IAM role
  name: ""

service:
  type: ClusterIP
  port: 80
  metricsPort: 8080

ingress:
  enabled: false
  className: nginx
  annotations: {}
  hosts:
    - host: analytics.local
      paths:
        - path: /
          pathType: ImplementationSpecific
  tls: []

resources:
  limits:
    cpu: 500m
    memory: 1Gi
  requests:
    cpu: 100m
    memory: 256Mi

autoscaling:
  enabled: true
  minReplicas: 2
  maxReplicas: 10
  targetCPUUtilizationPercentage: 70
  targetMemoryUtilizationPercentage: 80

keda:
  enabled: true
  triggers:
    - type: postgresql
      query: "SELECT COUNT(*) FROM wolverine_inbox WHERE status = 'Incoming'"
      targetValue: 10

cronjobs:
  daily:
    enabled: true
    schedule: "0 2 * * *"
    resources:
      limits:
        cpu: 2
        memory: 4Gi
  hourly:
    enabled: true
    schedule: "15 * * * *"
    resources:
      limits:
        cpu: 500m
        memory: 1Gi

analytics:
  enableRealTimeExport: true
  bufferSize: 50000
  batchSize: 5000
  flushInterval: 30s
  storage:
    provider: s3
    s3:
      bucket: analytics-data-lake
      region: us-east-1
      prefix: exports/

postgresql:
  enabled: false # Use external database
  connection: "Host=postgres;Database=marten"

monitoring:
  prometheus:
    enabled: true
    serviceMonitor: true
  grafana:
    enabled: true
    dashboards: true
```

### Install with Helm

```bash
# Install with default values
helm install analytics ./analytics-helm -n analytics

# Install with production values
helm install analytics ./analytics-helm \
  -n analytics \
  -f values.prod.yaml

# Upgrade
helm upgrade analytics ./analytics-helm \
  -n analytics \
  --set image.tag=v2.0.0

# Rollback
helm rollback analytics 1 -n analytics
```

## CI/CD Pipeline

### GitHub Actions

```yaml
# .github/workflows/deploy.yml
name: Deploy Analytics

on:
  push:
    branches: [main]
    paths:
      - 'src/**'
      - 'Dockerfile'
      - 'k8s/**'

env:
  REGISTRY: ghcr.io
  IMAGE_NAME: ${{ github.repository }}/analytics

jobs:
  build:
    runs-on: ubuntu-latest
    permissions:
      contents: read
      packages: write
    
    steps:
    - uses: actions/checkout@v3
    
    - name: Setup .NET
      uses: actions/setup-dotnet@v3
      with:
        dotnet-version: '9.0.x'
    
    - name: Test
      run: dotnet test --logger "console;verbosity=normal"
    
    - name: Log in to Registry
      uses: docker/login-action@v2
      with:
        registry: ${{ env.REGISTRY }}
        username: ${{ github.actor }}
        password: ${{ secrets.GITHUB_TOKEN }}
    
    - name: Build and push Docker image
      uses: docker/build-push-action@v4
      with:
        context: .
        push: true
        tags: |
          ${{ env.REGISTRY }}/${{ env.IMAGE_NAME }}:latest
          ${{ env.REGISTRY }}/${{ env.IMAGE_NAME }}:${{ github.sha }}
    
  deploy:
    needs: build
    runs-on: ubuntu-latest
    
    steps:
    - uses: actions/checkout@v3
    
    - name: Configure AWS credentials
      uses: aws-actions/configure-aws-credentials@v2
      with:
        aws-access-key-id: ${{ secrets.AWS_ACCESS_KEY_ID }}
        aws-secret-access-key: ${{ secrets.AWS_SECRET_ACCESS_KEY }}
        aws-region: us-east-1
    
    - name: Update kubeconfig
      run: |
        aws eks update-kubeconfig --name production-cluster
    
    - name: Deploy to Kubernetes
      run: |
        kubectl set image deployment/analytics-processor \
          analytics=${{ env.REGISTRY }}/${{ env.IMAGE_NAME }}:${{ github.sha }} \
          -n analytics
        
        kubectl rollout status deployment/analytics-processor -n analytics
    
    - name: Run smoke tests
      run: |
        kubectl exec -it deploy/analytics-processor -n analytics -- \
          dotnet Critter.Analytics.Cli.dll healthcheck
```

## Monitoring Setup

### Prometheus Configuration

```yaml
# prometheus-config.yaml
apiVersion: v1
kind: ConfigMap
metadata:
  name: prometheus-config
  namespace: monitoring
data:
  prometheus.yml: |
    global:
      scrape_interval: 30s
      evaluation_interval: 30s
    
    scrape_configs:
    - job_name: 'analytics'
      kubernetes_sd_configs:
      - role: pod
        namespaces:
          names:
          - analytics
      relabel_configs:
      - source_labels: [__meta_kubernetes_pod_annotation_prometheus_io_scrape]
        action: keep
        regex: true
      - source_labels: [__meta_kubernetes_pod_annotation_prometheus_io_path]
        action: replace
        target_label: __metrics_path__
        regex: (.+)
```

### Grafana Dashboard

```json
{
  "dashboard": {
    "title": "Analytics Export Dashboard",
    "panels": [
      {
        "title": "Events Per Second",
        "targets": [
          {
            "expr": "rate(analytics_events_processed_total[5m])"
          }
        ]
      },
      {
        "title": "Buffer Utilization",
        "targets": [
          {
            "expr": "analytics_buffer_utilization_percent"
          }
        ]
      },
      {
        "title": "Export Duration",
        "targets": [
          {
            "expr": "analytics_export_duration_seconds"
          }
        ]
      }
    ]
  }
}
```

## Production Checklist

### Pre-deployment

- [ ] Database connection tested
- [ ] Storage credentials configured
- [ ] Resource limits set appropriately
- [ ] Health checks configured
- [ ] Monitoring endpoints verified
- [ ] Security scanning completed
- [ ] Load testing performed

### Deployment

- [ ] Blue-green deployment strategy configured
- [ ] Rollback plan documented
- [ ] Database migrations completed
- [ ] Feature flags configured
- [ ] Circuit breakers enabled
- [ ] Rate limiting configured

### Post-deployment

- [ ] Metrics flowing to monitoring
- [ ] Alerts configured
- [ ] Documentation updated
- [ ] Runbook created
- [ ] Team trained
- [ ] Customer communication sent

### Security

- [ ] Secrets in secret manager
- [ ] Network policies configured
- [ ] Pod security policies applied
- [ ] RBAC configured
- [ ] Service mesh enabled (optional)
- [ ] Encryption at rest enabled
- [ ] Encryption in transit enabled

### Performance

- [ ] Autoscaling configured
- [ ] Resource requests/limits tuned
- [ ] Database connection pooling
- [ ] Caching strategy implemented
- [ ] CDN configured (if applicable)
- [ ] Compression enabled

### Disaster Recovery

- [ ] Backup strategy documented
- [ ] Recovery time objective (RTO) defined
- [ ] Recovery point objective (RPO) defined
- [ ] Failover tested
- [ ] Data retention policy configured
- [ ] Disaster recovery runbook created