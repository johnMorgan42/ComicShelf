pipeline {
    agent any
    stages {
        stage('Checkout') {
            steps {
                checkout scm
            }
        }
        stage('Build & Run') {
            steps {
                sh '''
                    export DOCKER_BUILDKIT=0
                    export COMPOSE_DOCKER_CLI_BUILD=0
                    docker compose down --remove-orphans || true
                    docker compose up -d --build
                '''
            }
        }
        stage('Test') {
            steps {
                sh '''
                    sleep 5
                    docker compose ps
                    docker compose logs --tail=20 comicshelf
                '''
            }
        }
    }
    post {
        always {
            sh 'docker compose down --remove-orphans || true'
        }
    }
}