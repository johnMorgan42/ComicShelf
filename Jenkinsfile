pipeline {
    agent any
    environment {
        DOCKER_IMAGE = "reminiscinglemon/comicshelf"
    }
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
        stage('Push to Docker Hub') {
            steps {
                withCredentials([usernamePassword(credentialsId: 'DockerHub', usernameVariable: 'DOCKER_USER', passwordVariable: 'DOCKER_PASS')]) {
                    sh '''
                        echo "$DOCKER_PASS" | docker login -u "$DOCKER_USER" --password-stdin
                        docker tag ${DOCKER_IMAGE}:latest ${DOCKER_IMAGE}:${BUILD_NUMBER}
                        docker push ${DOCKER_IMAGE}:latest
                        docker push ${DOCKER_IMAGE}:${BUILD_NUMBER}
                    '''
                }
            }
        }
    }
    post {
        always {
            sh '''
                docker compose down --remove-orphans || true
                docker logout || true
            '''
        }
    }
}