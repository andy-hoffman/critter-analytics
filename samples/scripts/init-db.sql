-- Initialize the sample application database with necessary extensions and settings

-- Enable necessary PostgreSQL extensions for Marten
CREATE EXTENSION IF NOT EXISTS "uuid-ossp";
CREATE EXTENSION IF NOT EXISTS "pgcrypto";

-- Set up database configuration optimized for Marten event sourcing
ALTER SYSTEM SET shared_preload_libraries = 'pg_stat_statements';
ALTER SYSTEM SET max_connections = 200;
ALTER SYSTEM SET shared_buffers = '256MB';
ALTER SYSTEM SET effective_cache_size = '1GB';
ALTER SYSTEM SET maintenance_work_mem = '64MB';
ALTER SYSTEM SET checkpoint_completion_target = 0.9;
ALTER SYSTEM SET wal_buffers = '16MB';
ALTER SYSTEM SET default_statistics_target = 100;
ALTER SYSTEM SET random_page_cost = 1.1;
ALTER SYSTEM SET effective_io_concurrency = 200;

-- Reload configuration
SELECT pg_reload_conf();

-- Create sample application user (if needed for production deployments)
-- DO $$ 
-- BEGIN
--     IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'sampleapp_user') THEN
--         CREATE ROLE sampleapp_user WITH LOGIN PASSWORD 'sampleapp_password';
--         GRANT CONNECT ON DATABASE sampleapp TO sampleapp_user;
--         GRANT CREATE ON SCHEMA public TO sampleapp_user;
--         GRANT USAGE ON SCHEMA public TO sampleapp_user;
--     END IF;
-- END $$;

-- Set timezone
SET timezone = 'UTC';

-- Log database initialization completion
DO $$
BEGIN
    RAISE NOTICE 'Sample App database initialized successfully at %', now();
END $$;