#!/bin/bash
set -e

echo "🚀 Setting up WolverineMarten.Analytics Sample Application..."

# Colors for output
RED='\033[0;31m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
BLUE='\033[0;34m'
NC='\033[0m' # No Color

# Function to print colored output
print_status() {
    echo -e "${BLUE}ℹ️  $1${NC}"
}

print_success() {
    echo -e "${GREEN}✅ $1${NC}"
}

print_warning() {
    echo -e "${YELLOW}⚠️  $1${NC}"
}

print_error() {
    echo -e "${RED}❌ $1${NC}"
}

# Check prerequisites
print_status "Checking prerequisites..."

if ! command -v docker &> /dev/null; then
    print_error "Docker is required but not installed. Please install Docker first."
    exit 1
fi

if ! command -v docker-compose &> /dev/null && ! docker compose version &> /dev/null; then
    print_error "Docker Compose is required but not installed. Please install Docker Compose first."
    exit 1
fi

print_success "Prerequisites check passed"

# Navigate to samples directory
SCRIPT_DIR="$( cd "$( dirname "${BASH_SOURCE[0]}" )" &> /dev/null && pwd )"
SAMPLES_DIR="$SCRIPT_DIR/.."
cd "$SAMPLES_DIR"

# Create .env file if it doesn't exist
if [ ! -f .env ]; then
    print_status "Creating .env file from template..."
    cp .env.example .env
    print_success ".env file created. You can modify it for your environment."
fi

# Create necessary directories
print_status "Creating directories..."
mkdir -p analytics-exports
mkdir -p logs
mkdir -p config/grafana/dashboards
mkdir -p config/grafana/datasources
print_success "Directories created"

# Set up MinIO bucket creation script
print_status "Creating MinIO setup script..."
cat > scripts/setup-minio.sh << 'EOF'
#!/bin/bash
# Wait for MinIO to be ready
echo "Waiting for MinIO to be ready..."
until curl -f http://localhost:9000/minio/health/live; do
    echo "MinIO is not ready yet. Waiting..."
    sleep 2
done

# Install mc (MinIO client) if not available
if ! command -v mc &> /dev/null; then
    echo "Installing MinIO client..."
    curl https://dl.min.io/client/mc/release/linux-amd64/mc \
        --create-dirs \
        -o /usr/local/bin/mc
    chmod +x /usr/local/bin/mc
fi

# Configure MinIO client
mc alias set local http://localhost:9000 minioadmin minioadmin123

# Create analytics-exports bucket
mc mb local/analytics-exports --ignore-existing

# Set public read policy for demo purposes (adjust for production)
mc anonymous set download local/analytics-exports

echo "MinIO bucket 'analytics-exports' created successfully"
EOF
chmod +x scripts/setup-minio.sh

print_success "MinIO setup script created"

# Build the sample application
print_status "Building sample application..."
if docker-compose build; then
    print_success "Sample application built successfully"
else
    print_error "Failed to build sample application"
    exit 1
fi

# Start the services
print_status "Starting services..."
if docker-compose up -d; then
    print_success "Services started successfully"
else
    print_error "Failed to start services"
    exit 1
fi

# Wait for services to be healthy
print_status "Waiting for services to be ready..."

# Wait for PostgreSQL
echo -n "Waiting for PostgreSQL"
until docker-compose exec -T postgres pg_isready -U postgres &> /dev/null; do
    echo -n "."
    sleep 2
done
echo ""
print_success "PostgreSQL is ready"

# Wait for MinIO
echo -n "Waiting for MinIO"
until curl -f http://localhost:9000/minio/health/live &> /dev/null; do
    echo -n "."
    sleep 2
done
echo ""
print_success "MinIO is ready"

# Set up MinIO bucket
print_status "Setting up MinIO bucket..."
if ./scripts/setup-minio.sh; then
    print_success "MinIO bucket configured"
else
    print_warning "MinIO bucket setup may have failed, but continuing..."
fi

# Wait for sample app
echo -n "Waiting for Sample App"
until curl -f http://localhost:8080/health &> /dev/null; do
    echo -n "."
    sleep 2
done
echo ""
print_success "Sample App is ready"

# Display information
echo ""
echo "🎉 Setup completed successfully!"
echo ""
echo "📋 Service Information:"
echo "  • Sample App:     http://localhost:8080"
echo "  • Swagger UI:     http://localhost:8080 (root URL)"
echo "  • PostgreSQL:     localhost:5432"
echo "  • MinIO Console:  http://localhost:9001 (minioadmin / minioadmin123)"
echo "  • MinIO API:      http://localhost:9000"
echo ""

if docker-compose --profile monitoring ps | grep -q "Up"; then
    echo "📊 Monitoring Services:"
    echo "  • Prometheus:     http://localhost:9090"
    echo "  • Grafana:        http://localhost:3000 (admin / admin123)"
    echo "  • Jaeger:         http://localhost:16686"
    echo ""
fi

echo "🔧 Useful Commands:"
echo "  • View logs:           docker-compose logs -f"
echo "  • Stop services:       docker-compose down"
echo "  • Start monitoring:    docker-compose --profile monitoring up -d"
echo "  • Generate sample data: curl -X POST http://localhost:8080/api/data/generate"
echo "  • Trigger export:      curl -X POST http://localhost:8080/api/export/incremental"
echo ""
echo "📖 For more information, see the README.md file"
echo ""
print_success "Happy analytics! 🚀"