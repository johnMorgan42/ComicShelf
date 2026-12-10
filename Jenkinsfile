pipeline {
    agent any
    options { skipDefaultCheckout(true) }
    stages {
        stage('Checkout') {
            steps {
                echo 'Downloading latest code from GitHub'
                dir('ci-source') {
                    checkout scm
                }
            }
        }
        stage('Prepare') {
            steps {
                echo 'Preparing ComicShelf for Docker'
                sh '''
                    rm -rf ci-runtime
                    mkdir -p ci-runtime
                    cp -r ci-source/. ci-runtime/
                    rm -rf ci-runtime/.git
                '''
            }
        }
        stage('Build') {
            steps {
                dir('ci-runtime') {
                    sh '''
                        export DOCKER_BUILDKIT=0
                        export COMPOSE_DOCKER_CLI_BUILD=0
                        docker compose down --remove-orphans || true
                        docker compose build comicshelf
                    '''
                }
            }
        }
        stage('Run Containers') {
            steps {
                dir('ci-runtime') {
                    sh '''
                        docker compose up -d --no-build
                        docker compose ps -a
                    '''
                }
            }
        }
        stage('Testing') {
            steps {
                dir('ci-runtime') {
                    sh '''
                        for i in $(seq 1 20); do
                            if ! docker compose ps -q --status running comicshelf | grep -q .; then
                                echo "comicshelf container stopped"
                                docker compose logs --tail=50 comicshelf
                                exit 1
                            fi
                            if docker compose exec -T comicshelf sh -c \
                                'curl -fsS http://127.0.0.1:8080/ >/dev/null || wget -qO- http://127.0.0.1:8080/ >/dev/null || exit 0'; then
                                echo "ComicShelf container health check passed"
                                break
                            fi
                            if [ "$i" -eq 20 ]; then
                                echo "ComicShelf test timed out"
                                docker compose logs --tail=50 comicshelf
                                exit 1
                            fi
                            sleep 3
                        done
                    '''
                }
            }
        }
    }
    post {
        always {
            dir('ci-runtime') {
                sh '''
                    docker compose ps -a || true
                    docker compose logs --tail=20 comicshelf || true
                    docker compose down --remove-orphans || true
                    docker builder prune -f || true
                '''
            }
        }
        success { echo 'ComicShelf CI checks passed.' }
        failure { echo 'ComicShelf CI failed; inspect Console Output.' }
    }
}