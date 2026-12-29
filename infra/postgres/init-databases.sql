-- Initialize additional logical database for Notification Service.
-- Note: document_db is created automatically by POSTGRES_DB in docker-compose.yml.
SELECT 'CREATE DATABASE notification_db'
WHERE NOT EXISTS (
    SELECT FROM pg_database WHERE datname = 'notification_db'
)\gexec
